// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;
using Lumora.Core;
using Lumora.Source.Godot.Bootstrap;
using Lumora.Source.Godot.Rendering;

namespace Lumora.Source.UI;

public partial class SettingsApplier : Node
{
    public override void _Ready()
    {
        base._Ready();
        EngineSettings.Load();
        EngineSettings.Changed += ApplyOnMain;
        XRModeManager.ModeChanged += OnXrModeChanged;
        if (OS.GetName() == "Linux" && !_focusKnown)
        {
            var root = GetTree().Root;
            // on Wayland HasFocus follows the pointer, the Window cache follows focus events - xlinka
            _background = DisplayServer.GetName() == "Wayland" ? Window.GetFocusedWindow() != root : !root.HasFocus();
            Lumora.Core.Engine.Current?.InputInterface?.ReportWindowFocus(!_background);
        }
        // rotating or unfolding a phone gives the window a different panel size
        if (AndroidDeviceMode.IsPhone)
            GetTree().Root.SizeChanged += ApplyHandheldResolution;
        Apply();
        WorkerLanes.LowerPool();
        // the log's now-and-then line on where the graphics card's time goes
        AddChild(new Lumora.Godot.Debug.GpuPassTimes { Name = "GpuPassTimes" });
    }

    // a setting can change on the world thread, the window and the swap chain only take calls from main. the world thread
    // holds godots main role during a frame so the id check alone says main there -xlinka
    private volatile bool _applyQueued;

    private void ApplyOnMain()
    {
        if (!Lumora.Core.WorldStepper.OnWorldThread && OS.GetThreadCallerId() == OS.GetMainThreadId())
        {
            Apply();
            return;
        }
        if (_applyQueued)
            return;
        _applyQueued = true;
        Callable.From(ApplyQueued).CallDeferred();
    }

    private void ApplyQueued()
    {
        _applyQueued = false;
        if (IsInstanceValid(this) && IsInsideTree())
            Apply();
    }

    public override void _ExitTree()
    {
        EngineSettings.Changed -= ApplyOnMain;
        XRModeManager.ModeChanged -= OnXrModeChanged;
        if (AndroidDeviceMode.IsPhone && GetTree()?.Root is { } root)
            root.SizeChanged -= ApplyHandheldResolution;
        base._ExitTree();
    }

    // differential apply, Changed fires on every settings write, every slider tick too, so only touch subsystems whose
    // value changed
    // reassigning render scale or vsync per tick stalls the bloody renderer
    private int? _appliedMaxFps;
    private bool? _appliedFullscreen;
    private float? _appliedRenderScale;
    private float? _appliedMeshLodThreshold;
    private bool? _appliedDynamicResolution;
    private int? _appliedUpscaler;
    private int? _appliedResolutionHeight;
    private float _resolutionScale = 1f;
    private float? _appliedUserHeight;
    private int? _appliedBackgroundFps;
    private Lumora.Godot.Hooks.SkyEnvironment.PostSettings? _appliedPost;
    private int? _appliedAntiAliasing;
    private int? _appliedAoQuality;
    private int? _appliedSsilQuality;
    private int? _appliedHeadsetAntiAliasing;
    private float? _appliedHeadsetRenderScale;
    private int? _appliedFoveation;
    private Viewport? _appliedHeadsetViewport;
    private OpenXRInterface? _appliedHeadsetInterface;
    private int? _appliedShadowQuality;
    private string? _appliedInputDevice;
    private string? _appliedOutputDevice;

    // Linux compositors can block a covered windows swap and a frame cap cant wake it - xlinka
    private bool _background;
    private bool _focusKnown;

    // a camera on the window is there to be recorded and the recorder has focus, so the background cap stays off while
    // it's up -xlinka
    private bool _feedCapLifted;

    // --Lumora-Debug console leaves the game unfocused, the background cap would have the profiler measuring the limiter -xlinka
    private static readonly bool ProfilingRun = LaunchArgs.HasFlag(LaunchArgs.DebugFlag);
    private bool _backgroundThrottled;


    // FIFO rounds work up to display intervals, mailbox avoids that pacing without tearing - xlinka
    // default is FIFO, the launch flag overrides settings for one run - xlinka
    // VR disables monitor vsync because OpenXR already paces the headset - xlinka
    private const string VSyncModeKey = "Engine.Video.VSyncMode";
    private const string VSyncOverrideFlag = "--Lumora-VSync";
    private static readonly string? VSyncOverride = LaunchArgs.ReadValue(VSyncOverrideFlag);
    private DisplayServer.VSyncMode? _appliedVsyncMode;

    private void Apply()
    {
        RenderThreadModel.Follow();
        ApplyVSync();

        if (_appliedMaxFps != EngineSettings.MaxFps || _appliedBackgroundFps != EngineSettings.BackgroundFps)
        {
            _appliedMaxFps = EngineSettings.MaxFps;
            _appliedBackgroundFps = EngineSettings.BackgroundFps;
            ApplyEffectiveFps();
            Lumora.Core.Logging.Logger.Debug($"Settings: fps limit -> {(EngineSettings.MaxFps == 0 ? "off" : EngineSettings.MaxFps.ToString())} (background {(EngineSettings.BackgroundFps == 0 ? "off" : EngineSettings.BackgroundFps.ToString())})");
        }

        if (_appliedFullscreen != EngineSettings.Fullscreen)
        {
            _appliedFullscreen = EngineSettings.Fullscreen;
            if (!OS.HasFeature("android"))
                ApplyWindowMode(EngineSettings.Fullscreen);
            ApplyResolution();
        }

        if (_appliedResolutionHeight != EngineSettings.ResolutionHeight)
        {
            _appliedResolutionHeight = EngineSettings.ResolutionHeight;
            ApplyResolution();
            Lumora.Core.Logging.Logger.Debug($"Settings: resolution -> {EngineSettings.DescribeResolutionHeight(EngineSettings.ResolutionHeight)}");
        }

        if (_appliedRenderScale != EngineSettings.RenderScale)
        {
            _appliedRenderScale = EngineSettings.RenderScale;
            ApplyRenderScaleCeiling();
        }

        if (_appliedDynamicResolution != EngineSettings.DynamicResolution)
        {
            _appliedDynamicResolution = EngineSettings.DynamicResolution;
            ApplyRenderScaleCeiling();
            Lumora.Core.Logging.Logger.Debug($"Settings: dynamic resolution -> {(EngineSettings.DynamicResolution ? "on" : "off")}");
        }

        if (_appliedUpscaler != EngineSettings.Upscaler)
        {
            _appliedUpscaler = EngineSettings.Upscaler;
            ApplyUpscaler();
            Lumora.Core.Logging.Logger.Debug($"Settings: upscaler -> {EngineSettings.DescribeUpscaler(EngineSettings.Upscaler)}");
        }

        // the whole post stack lives on one Environment, so one changed value rewrites the set instead of a walk over every
        // claimed environment per setting
        // the eyes and the window share that Environment and only one of them draws the world at a time, so it takes the
        // occlusion and indirect lighting rows of whichever does. a mode switch lands here through OnXrModeChanged - xlinka
        bool headset = HeadsetOwnsFrameTiming();
        var post = new Lumora.Godot.Hooks.SkyEnvironment.PostSettings
        {
            Bloom = EngineSettings.ReduceFlashing ? 0f : EngineSettings.Bloom,
            AmbientOcclusion = headset ? EngineSettings.AmbientOcclusionVR : EngineSettings.AmbientOcclusion,
            ScreenSpaceReflections = EngineSettings.ScreenSpaceReflections,
            ScreenSpaceIndirectLighting = headset ? EngineSettings.ScreenSpaceIndirectLightingVR : EngineSettings.ScreenSpaceIndirectLighting,
            WorldPostOff = EngineSettings.ReduceFlashing || !EngineSettings.WorldPostProcessing,
        };
        int aoQuality = headset ? EngineSettings.AmbientOcclusionQualityVR : EngineSettings.AmbientOcclusionQuality;
        int ssilQuality = headset ? EngineSettings.IndirectLightingQualityVR : EngineSettings.IndirectLightingQuality;
        if (GraphicsPolicy.AllowsScreenEffects && (_appliedAoQuality != aoQuality || _appliedSsilQuality != ssilQuality))
        {
            _appliedAoQuality = aoQuality;
            _appliedSsilQuality = ssilQuality;
            ApplyEffectQuality(aoQuality, ssilQuality, headset);
        }

        ApplyHeadsetSettings();

        if (!_appliedPost.HasValue || !_appliedPost.Value.Equals(post))
        {
            _appliedPost = post;
            Lumora.Godot.Hooks.SkyEnvironment.ApplyPostSettings(in post, this);
            string rendering = Lumora.Godot.Hooks.SkyEnvironment.DescribeRendering(this);
            string postLine = $"Settings: post -> (bloom {post.Bloom:0.##}, ao {post.AmbientOcclusion:0.##}, "
                + $"ssil {(post.ScreenSpaceIndirectLighting ? "on" : "off")}, ssr {(post.ScreenSpaceReflections ? "on" : "off")}"
                + $"{(headset ? ", headset rows" : string.Empty)}); "
                + rendering;
            // every slider tick lands here, only log when what renders isn't the environment the settings went into -xlinka
            if (rendering.Contains("DIFFERS", System.StringComparison.Ordinal))
                Lumora.Core.Logging.Logger.Log(postLine);
            else
                Lumora.Core.Logging.Logger.Debug(postLine);
        }

        if (_appliedAntiAliasing != EngineSettings.AntiAliasing)
        {
            _appliedAntiAliasing = EngineSettings.AntiAliasing;
            var viewport = GetViewport();
            if (viewport != null && !viewport.UseXR && !HeadsetOwnsFrameTiming())
            {
                ViewportQuality.ApplyAntiAliasing(viewport, EngineSettings.AntiAliasing);
            }
            Lumora.Core.Logging.Logger.Debug($"Settings: desktop anti-aliasing -> {EngineSettings.DescribeAntiAliasing(EngineSettings.AntiAliasing)}"
                + (HeadsetOwnsFrameTiming() ? " (VR quality profile remains active)" : string.Empty));
        }

        if (_appliedShadowQuality != EngineSettings.ShadowQuality)
        {
            _appliedShadowQuality = EngineSettings.ShadowQuality;
            // desktop preferences must not replace the standalone shadow budget at boot or on Save
            // soft presets start at Godots Medium cos Soft Low stipples avatar shadows without TAA, looks like shit
            var quality = EngineSettings.ShadowQuality switch
            {
                0 => RenderingServer.ShadowQuality.Hard,
                2 => RenderingServer.ShadowQuality.SoftHigh,
                3 => RenderingServer.ShadowQuality.SoftUltra,
                _ => RenderingServer.ShadowQuality.SoftMedium,
            };
            // handed over when the worker pool is quiet cos a new filter rebuilds every materials pipelines, see ShadowFilter
            Lumora.Godot.Helpers.ShadowFilter.Want(EngineSettings.ShadowQuality, quality);
            Lumora.Core.Logging.Logger.Debug($"Settings: shadow quality -> {EngineSettings.DescribeShadowQuality(EngineSettings.ShadowQuality)}");
        }

        if (_appliedMeshLodThreshold != EngineSettings.MeshLodThreshold)
        {
            _appliedMeshLodThreshold = EngineSettings.MeshLodThreshold;
            ApplyMeshLodThreshold(GetTree()?.Root, EngineSettings.MeshLodThreshold);
            Lumora.Core.Logging.Logger.Debug($"Settings: mesh LOD threshold -> {EngineSettings.DescribeMeshLodThreshold(EngineSettings.MeshLodThreshold)}");
        }

        // master volume is the mixers gain, AudioSystem every frame, so applying it to the platform bus too squares it -xlinka

        ApplyAudioDevices();

        if (_appliedUserHeight != EngineSettings.UserHeight)
        {
            _appliedUserHeight = EngineSettings.UserHeight;
            // calibrated height goes to the input layer, AvatarIK.MaybeRescaleAvatar reads it and rescales the avatar to match
            // eye height live -xlinka
            var input = Lumora.Core.Engine.Current?.InputInterface;
            if (input != null)
                input.UserHeight = EngineSettings.UserHeight;
        }
    }

    // mic and speakers. nothing is cached until the platform seam exists, so a change made before boot finished gets
    // applied then, not marked done -xlinka
    private void ApplyAudioDevices()
    {
        var devices = Lumora.Core.Engine.Current?.AudioSystem?.DevicePlatform;
        if (devices == null)
            return;

        if (_appliedInputDevice != EngineSettings.AudioInputDevice)
        {
            _appliedInputDevice = EngineSettings.AudioInputDevice;
            devices.ApplyInput(_appliedInputDevice);
        }

        if (_appliedOutputDevice != EngineSettings.AudioOutputDevice)
        {
            _appliedOutputDevice = EngineSettings.AudioOutputDevice;
            devices.ApplyOutput(_appliedOutputDevice);
        }
    }

    private void ApplyHeadsetSettings()
    {
        var manager = XRModeManager.Instance;
        if (manager == null || !GodotObject.IsInstanceValid(manager) || !manager.IsVRActive)
            return;
        var eyes = manager.HeadsetViewport;
        if (eyes == null || !eyes.UseXR)
            return;
        var xr = XRServer.FindInterface("OpenXR") as OpenXRInterface;
        if (xr == null || !GodotObject.IsInstanceValid(xr) || !xr.IsInitialized())
            return;

        int antiAliasing = EngineSettings.HeadsetAntiAliasing;
        int foveation = EngineSettings.FoveatedRendering;
        float renderScale = GraphicsPolicy.IsAndroid ? EngineSettings.RenderScale : 1f;
        if (_appliedHeadsetAntiAliasing == antiAliasing && _appliedFoveation == foveation
            && _appliedHeadsetRenderScale == renderScale
            && _appliedHeadsetViewport == eyes && _appliedHeadsetInterface == xr)
            return;

        // XR starts before settings load. Only cache a value after it reaches the eye viewport. - xlinka
        ViewportQuality.ApplyHeadsetQuality(eyes, xr);
        _appliedHeadsetAntiAliasing = antiAliasing;
        _appliedHeadsetRenderScale = renderScale;
        _appliedFoveation = foveation;
        _appliedHeadsetViewport = eyes;
        _appliedHeadsetInterface = xr;
        Lumora.Core.Logging.Logger.Debug($"Settings: headset anti-aliasing -> {EngineSettings.DescribeAntiAliasing(antiAliasing)}, "
            + $"foveated rendering -> {EngineSettings.FoveatedRenderingOptions[foveation]}");
    }

    private void OnXrModeChanged(bool vrActive)
    {
        // a session can stay initialized in desktop mode. restore current prefs, VR edits included, not the cached pre-VR
        // settings on the root viewport
        _appliedAntiAliasing = null;
        _appliedHeadsetAntiAliasing = null;
        _appliedHeadsetRenderScale = null;
        _appliedFoveation = null;
        _appliedHeadsetViewport = null;
        _appliedHeadsetInterface = null;
        _smoothedFrame = 0;
        _sinceDecision = 0;
        WorkerLanes.NoteMode(vrActive);
        ApplyRenderScaleCeiling();
        ApplyUpscaler();
        Apply();
        ApplyEffectiveFps();
    }

    private DisplayServer.VSyncMode ResolveVSyncMode()
    {
        string choice = VSyncOverride
            ?? (EngineSettings.VSync ? Settings.ReadValue<string>(VSyncModeKey, "fifo") : "off");

        return WindowVSync.Resolve(choice, HeadsetOwnsFrameTiming(), OS.GetName() == "Linux", _background);
    }

    // compare against the last requested mode not the windows, Godot falls back to FIFO on an unsupported mode
    // so comparing the window would re-request it, swapchain rebuild, on every settings write, fucking hell
    private void ApplyVSync()
    {
        // OpenXR owns the Android headset surface, touching window VSync can recreate it mid handoff - xlinka
        if (AndroidDeviceMode.IsHeadset)
            return;
        var mode = ResolveVSyncMode();
        // a window left off while vsync is wanted gets it again, not only a changed request. a VR switch writes the
        // window's vsync itself and one that failed partway left it off in desktop mode with this cache still saying on,
        // issue 445. one way only, Godot falls back from an unsupported mode to fifo and never to off, so off asked and
        // on shown is that fallback and asking again would rebuild the window's pictures on every settings write - xlinka
        bool offButWanted = mode != DisplayServer.VSyncMode.Disabled
            && DisplayServer.WindowGetVsyncMode() == DisplayServer.VSyncMode.Disabled;
        if (_appliedVsyncMode == mode && !offButWanted)
            return;
        _appliedVsyncMode = mode;

        if (DisplayServer.WindowGetVsyncMode() != mode)
            DisplayServer.WindowSetVsyncMode(mode);

        Lumora.Core.Logging.Logger.Debug($"Settings: vsync -> {DescribeVSync(mode)}"
            + (VSyncOverride != null ? $" ({VSyncOverrideFlag}={VSyncOverride})" : string.Empty)
            + (HeadsetOwnsFrameTiming() ? " (headset paces the frame)"
                : _background && OS.GetName() == "Linux" ? " (Linux background window)" : string.Empty));
    }

    private static string DescribeVSync(DisplayServer.VSyncMode mode) => mode switch
    {
        DisplayServer.VSyncMode.Disabled => "off",
        DisplayServer.VSyncMode.Mailbox => "on (mailbox)",
        DisplayServer.VSyncMode.Adaptive => "on (adaptive)",
        _ => "on",
    };

    // headset is rendering with VR mode on, not just holding a session. after F8 to desktop the OpenXR session stays up
    // but no viewport draws through it
    // so the monitor swap is the only pacing left and the users vsync choice applies again
    private static bool HeadsetOwnsFrameTiming()
    {
        var manager = XRModeManager.Instance;
        if (manager != null && GodotObject.IsInstanceValid(manager))
            return manager.IsVRActive;
        return IsVrActive();
    }

    // windowed only leaves fullscreen, a maximized or minimized window is the player's own. the first apply lands at the
    // end of loading and setting Windowed there restored a window maximized during it, one more resize and swap chain
    // rebuild right where Linux players froze (issue 314) -xlinka
    private static void ApplyWindowMode(bool fullscreen)
    {
        var mode = DisplayServer.WindowGetMode();
        bool isFullscreen = mode is DisplayServer.WindowMode.Fullscreen or DisplayServer.WindowMode.ExclusiveFullscreen;
        if (fullscreen && !isFullscreen)
            DisplayServer.WindowSetMode(DisplayServer.WindowMode.Fullscreen);
        else if (!fullscreen && isFullscreen)
            DisplayServer.WindowSetMode(DisplayServer.WindowMode.Windowed);
    }

    // RESOLUTION
    // Godots fullscreen is borderless and takes no display mode, cheers, so the 3D buffer renders at the chosen height -xlinka
    private void ApplyResolution()
    {
        if (OS.HasFeature("android"))
        {
            // headset eye resolution comes from OpenXR, never the desktop window pref
            if (AndroidDeviceMode.IsPhone)
                ApplyHandheldResolution();
            return;
        }

        int height = EngineSettings.ResolutionHeight;
        var screen = DisplayServer.ScreenGetSize(DisplayServer.WindowGetCurrentScreen());
        if (screen.Y <= 0)
            return;

        if (height <= 0 || height >= screen.Y)
        {
            _resolutionScale = 1f;
            ApplyRenderScaleCeiling();
            return;
        }

        if (EngineSettings.Fullscreen)
        {
            _resolutionScale = (float)height / screen.Y;
        }
        else
        {
            _resolutionScale = 1f;
            int width = (int)System.Math.Round(height * ((float)screen.X / screen.Y));
            // a maximized window stays the size the player made it
            if (DisplayServer.WindowGetMode() == DisplayServer.WindowMode.Windowed)
                DisplayServer.WindowSetSize(new Vector2I(System.Math.Max(width, 640), System.Math.Max(height, 480)));
        }

        ApplyRenderScaleCeiling();
    }

    private const int HandheldMaxRenderLines = 1080;
    private const float HandheldMaxPanelFraction = 0.75f;

    private void ApplyHandheldResolution()
    {
        var window = DisplayServer.WindowGetSize();
        int lines = System.Math.Min(window.X, window.Y);
        if (lines <= 0)
            return;
        float scale = System.Math.Min(HandheldMaxPanelFraction, (float)HandheldMaxRenderLines / lines);
        bool changed = System.Math.Abs(scale - _resolutionScale) > 0.001f;
        _resolutionScale = scale;
        ApplyRenderScaleCeiling();
        if (changed)
            Lumora.Core.Logging.Logger.Log($"Settings: phone panel {window.X}x{window.Y}, world renders at {scale * 100f:0}% before Render Scale");
    }

    private float RenderScaleCeiling => EngineSettings.RenderScale * _resolutionScale;

    private void ApplyRenderScaleCeiling()
    {
        _dynamicScale = RenderScaleCeiling;
        var root = GetTree()?.Root;
        if (root != null && !root.UseXR && !HeadsetOwnsFrameTiming())
            root.Scaling3DScale = _dynamicScale;
    }

    // occlusion and indirect lighting sample counts, one for every view in the process, so the drawing mode's rows win.
    // half size, the blurs and the 50 to 300 m fade stay as they were whatever the quality -xlinka
    private static void ApplyEffectQuality(int aoQuality, int ssilQuality, bool headset)
    {
        var ao = aoQuality switch
        {
            0 => RenderingServer.EnvironmentSsaoQuality.Low,
            1 => RenderingServer.EnvironmentSsaoQuality.Medium,
            _ => RenderingServer.EnvironmentSsaoQuality.High,
        };
        var ssil = ssilQuality switch
        {
            0 => RenderingServer.EnvironmentSsilQuality.Low,
            1 => RenderingServer.EnvironmentSsilQuality.Medium,
            _ => RenderingServer.EnvironmentSsilQuality.High,
        };
        RenderingServer.EnvironmentSetSsaoQuality(ao, true, 0.5f, 3, 50f, 300f);
        RenderingServer.EnvironmentSetSsilQuality(ssil, true, 0.5f, 4, 50f, 300f);
        Lumora.Core.Logging.Logger.Debug($"Settings: ambient occlusion quality -> {ao}, indirect lighting quality -> {ssil}{(headset ? " (headset rows)" : string.Empty)}");
    }

    // FSR is Forward+ only and only acts below 1.0 scale. XR stays bilinear, the mobile renderer has neither mode
    // and FSR2 through OpenXR is a known Godot bug where the image doesnt improve for shit -xlinka
    private void ApplyUpscaler()
    {
        var root = GetTree()?.Root;
        if (root == null || root.UseXR || HeadsetOwnsFrameTiming())
            return;

        // not offered on android, and a choice synced from a PC must not turn FSR 2 on there
        root.Scaling3DMode = !GraphicsPolicy.AllowsUpscaling ? Viewport.Scaling3DModeEnum.Bilinear : EngineSettings.Upscaler switch
        {
            1 => Viewport.Scaling3DModeEnum.Fsr,
            2 => Viewport.Scaling3DModeEnum.Fsr2,
            _ => Viewport.Scaling3DModeEnum.Bilinear
        };
    }

    // ADAPTIVE RESOLUTION -xlinka
    private const float ScaleFloor = 0.5f;
    private const float ScaleFallStep = 0.05f;
    private const float ScaleRiseStep = 0.02f;
    private const double DecideInterval = 0.4;

    private float _dynamicScale = 1f;
    private double _smoothedFrame;
    private double _sinceDecision;
    private ViewportReadings? _measured;

    public override void _Process(double delta)
    {
        using var godotSideCost = global::Lumora.Godot.Hooks.GodotSideCost.Time("SettingsApplier");
        base._Process(delta);
        Lumora.Godot.Helpers.ShadowFilter.Tick();
        MsaaHandover.Tick();
        WorkerLanes.Reap();
        if (_appliedHeadsetAntiAliasing != EngineSettings.HeadsetAntiAliasing || _appliedFoveation != EngineSettings.FoveatedRendering
            || _appliedHeadsetRenderScale != (GraphicsPolicy.IsAndroid ? EngineSettings.RenderScale : 1f))
            ApplyHeadsetSettings();

        if (XRModeManager.FeedOnWindow != _feedCapLifted)
        {
            _feedCapLifted = XRModeManager.FeedOnWindow;
            ApplyEffectiveFps();
        }

        if (!EngineSettings.DynamicResolution || _background)
            return;

        // XR owns its render target scale, see ViewportQuality, dont fight it
        if (HeadsetOwnsFrameTiming())
            return;

        var root = GetTree()?.Root;
        if (root == null || root.UseXR || delta <= 0.0)
            return;

        // MEASURED render time not frame delta, with vsync delta sits on the refresh interval and headroom stays invisible -xlinka
        var viewportRid = root.GetViewportRid();
        if (_measured == null || _measured.Viewport != viewportRid)
        {
            _measured = new ViewportReadings(viewportRid, counts: false);
            return;
        }

        _measured.Refresh();
        double cost = System.Math.Max(_measured.GpuMs, _measured.CpuMs) / 1000.0;
        if (cost <= 0.0)
            return;   // nothing measured yet or the driver wont report it, leave the scale alone

        _smoothedFrame = _smoothedFrame <= 0.0 ? cost : _smoothedFrame + (cost - _smoothedFrame) * 0.1;

        _sinceDecision += delta;
        if (_sinceDecision < DecideInterval)
            return;
        _sinceDecision = 0.0;

        double targetFps = EngineSettings.MaxFps > 0 ? EngineSettings.MaxFps : ScreenRefreshRate();
        if (targetFps < 30.0)
            targetFps = 30.0;
        double target = 1.0 / targetFps;

        float ceiling = RenderScaleCeiling;
        float previous = _dynamicScale;

        // rendering isn't the whole frame, so aim it at most of the budget, and only add pixels back when comfortably under
        if (_smoothedFrame > target * 0.85)
            _dynamicScale -= ScaleFallStep;
        else if (_smoothedFrame < target * 0.60)
            _dynamicScale += ScaleRiseStep;

        float floor = GraphicsPolicy.DynamicResolutionFloor(ScaleFloor, _resolutionScale);
        if (_dynamicScale < floor) _dynamicScale = floor;
        if (_dynamicScale > ceiling) _dynamicScale = ceiling;

        if (Mathf.Abs(_dynamicScale - previous) > 0.001f)
            root.Scaling3DScale = _dynamicScale;
    }

    private static double ScreenRefreshRate()
    {
        float hz = DisplayServer.ScreenGetRefreshRate(DisplayServer.WindowGetCurrentScreen());
        // server returns -1 on displays it can't read
        return hz > 1f ? hz : 60.0;
    }

    public override void _Notification(int what)
    {
        base._Notification(what);
        switch (what)
        {
            case (int)NotificationApplicationFocusOut:
            case (int)NotificationWMWindowFocusOut:
                SetBackground(true);
                break;
            case (int)NotificationApplicationFocusIn:
            case (int)NotificationWMWindowFocusIn:
                SetBackground(false);
                break;
        }
    }

    private void SetBackground(bool background)
    {
        _focusKnown = true;
        Lumora.Core.Engine.Current?.InputInterface?.ReportWindowFocus(!background);
        if (_background == background)
        {
            return;
        }

        _background = background;
        ApplyVSync();
        ApplyEffectiveFps();
    }

    private void ApplyEffectiveFps()
    {
        int userCap = EngineSettings.MaxFps;
        bool inVr = HeadsetOwnsFrameTiming();
        // a desktop cap of 60 must not hold a 72/90/120 Hz headset under its refresh rate
        int effective = inVr ? 0 : userCap;
        bool throttled = false;

        if (_background && !inVr && !ProfilingRun && !_feedCapLifted)
        {
            int backgroundCap = EngineSettings.BackgroundFps;
            if (backgroundCap > 0)
            {
                effective = userCap == 0 ? backgroundCap : System.Math.Min(userCap, backgroundCap);
                throttled = effective != userCap;
            }
        }

        global::Godot.Engine.MaxFps = effective;
        Lumora.Core.FrameWatch.FrameCap = effective;

        if (throttled != _backgroundThrottled)
        {
            _backgroundThrottled = throttled;
            Lumora.Core.Logging.Logger.Debug(throttled
                ? $"Settings: window unfocused, fps capped to {effective} until focus returns"
                : "Settings: window focused, background fps cap lifted");
        }
        else if (_background && !throttled && ProfilingRun && EngineSettings.BackgroundFps > 0 && !inVr)
        {
            Lumora.Core.Logging.Logger.Debug("Settings: window unfocused, background fps cap suspended for the profiling run");
        }
    }

    private static void ApplyMeshLodThreshold(Node? node, float threshold)
    {
        if (node == null)
            return;

        if (node is Viewport viewport)
            viewport.MeshLodThreshold = threshold;

        foreach (var child in node.GetChildren())
            ApplyMeshLodThreshold(child, threshold);
    }

    private static bool IsVrActive()
        => XRServer.FindInterface("OpenXR")?.IsInitialized() == true;
}
