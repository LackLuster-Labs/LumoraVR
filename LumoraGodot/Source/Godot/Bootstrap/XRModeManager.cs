// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading.Tasks;
using Godot;
using Lumora.Core.Input;
using Lumora.Source.Input;
using Lumora.Source.Godot.Input;
using Lumora.Source.Godot.Input.Drivers;
using Lumora.Source.Godot.Rendering;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Source.Godot.Bootstrap;

public partial class XRModeManager : Node
{
    public static XRModeManager Instance { get; private set; } = null!;

    // true = VR is now active, false = Desktop is now active
    public static event Action<bool> ModeChanged = null!;

    // VR = the XRCamera3D under XROrigin3D. desktop = _mainCamera, the mono Camera3D LumoraEngineRunner resolved from
    // %DesktopCamera
    public Camera3D CurrentCamera => IsVRActive ? _xrCamera : _mainCamera;

    // STATE
    public bool IsVRActive { get; private set; }

    // the runtime ended its session and the game let go of it. Godot cannot make a new runtime instance in a running
    // process, so VR stays off until a restart - xlinka
    public bool RuntimeGone { get; private set; }
    private bool _runtimeGoneLogged;

    private bool _initialized = false;
    private bool _switching   = false;
    private bool _toggleQueued = false;
    private bool? _queuedVRTarget;
    private ulong _lastSwitchMsec = 0;
    private bool _xrAvailable = false;
    private bool _spectatorMirrorLogShown = false;

    // XR viewport texture is a two-layer array, the canvas shows it black, bloody brilliant. the patched engine copies
    // the left eye out for the window, see EyeMirror. a stock engine keeps this second render, trimmed -xlinka
    private bool _cheapMirrorApplied;
    private Vector2 _mirrorSizeApplied;
    private Viewport.Scaling3DModeEnum _savedScalingMode;
    private float _savedScalingScale;
    private Viewport.Msaa _savedMsaa;
    private Viewport.ScreenSpaceAAEnum _savedScreenSpaceAA;
    private bool _savedTaa;

    private const ulong SwitchCooldownMsec = 500;

    // the xr-desktop-idle engine patch - xlinka
    private static readonly StringName FrameLoopIdleMethod = new("set_frame_loop_idle");

    // the engine took the headset frame loop off, no frame waits while the session sits behind the desktop view - xlinka
    public bool FrameLoopResting { get; private set; }

    // REFERENCES (provided at Initialize)
    private Lumora.Core.Engine _engine = null!;
    private HeadOutput         _headOutput = null!;
    private InputInterface     _inputInterface = null!;
    private Camera3D           _mainCamera = null!;
    private GodotVRDriver      _vrDriver = null!;

    // MANAGED INPUT NODES
    // desktop-only scene overlays. VR has no per-mode node, controller and head poses go through the InputInterface
    // drivers -xlinka
    private DesktopInput             _desktopInput = null!;
    private DesktopCameraController  _desktopCamera = null!;

    // XR SCENE NODES
    // Bootstrap.tscn owns the XR sub-tree, these are refs
    private XROrigin3D _xrOrigin = null!;
    private XRCamera3D _xrCamera = null!;
    private Viewport   _xrViewport = null!;


    //  KEY DETECTION



    //  INITIALIZATION


    // call this once after the engine is fully ready
    public void Initialize(
        Lumora.Core.Engine engine,
        HeadOutput         headOutput,
        InputInterface     inputInterface,
        Camera3D           mainCamera,
        GodotVRDriver      vrDriver,
        bool               startingInVR,
        bool               allowAutoVr = true)
    {
        _autoVrAllowed = allowAutoVr;
        _engine         = engine;
        _headOutput     = headOutput;
        _inputInterface = inputInterface;
        _mainCamera     = mainCamera;
        _vrDriver       = vrDriver;
        IsVRActive      = startingInVR;
        Instance        = this;
        _xrAvailable    = startingInVR;

        // Bootstrap.tscn XR nodes live for the whole process
        // look up via CurrentScene cos XRModeManager is added at runtime with no Owner so GetNode("%X") from this
        // fails, classic godot
        var sceneRoot = GetTree()?.CurrentScene;
        _xrOrigin = sceneRoot?.GetNodeOrNull<XROrigin3D>("%XROrigin3D")!;
        _xrCamera = sceneRoot?.GetNodeOrNull<XRCamera3D>("%XRCamera3D")!;
        _xrViewport = XRViewportLayout.Ensure(sceneRoot ?? this, GetViewport());

        ApplyRenderingMode(startingInVR);
        _headOutput?.NotifyVRActiveChanged(startingInVR);
        _headOutput?.SwitchOutputType(startingInVR ? HeadOutput.OutputType.VR : HeadOutput.OutputType.Screen);

        // desktop needs its scene overlay, cursor, raycast, camera controller, VR has nothing extra -xlinka
        if (!startingInVR)
            SetupDesktopInput();

        _initialized = true;
        // settings can load before XR detection finishes. fire on the initial mode too so desktop frame caps and
        // vsync get released on a VR boot, not only after F8
        ModeChanged?.Invoke(startingInVR);

        var keyHint = OS.HasFeature("editor") ? "Shift+F8 (editor)" : "F8";
        LumoraLogger.Log($"XRModeManager: Initialized. Mode={( startingInVR ? "VR" : "Desktop" )}");
        LumoraLogger.Debug($"XRModeManager: Press {keyHint} at any time to toggle between Desktop and VR.");
        if (!IsStandalone)
            LumoraLogger.Debug("XRModeManager: Press F9 to re-detect a headset plugged in after launch "
                           + "(one way into VR, never out of it).");
    }


    //  INPUT HANDLING


    // _Input is diagnostic ONLY, logs if F8 ever reaches the event pipeline
    // the real toggle is the _Process polling below, focused Controls can't eat that
    public override void _Input(InputEvent @event)
    {
        if (@event is InputEventKey key && key.Pressed && !key.Echo &&
            (key.PhysicalKeycode == global::Godot.Key.F8 || key.Keycode == global::Godot.Key.F8))
        {
            LumoraLogger.Debug($"XRModeManager: F8 _Input event (shift={key.ShiftPressed}, ctrl={key.CtrlPressed}, alt={key.AltPressed})");
        }
    }

    // standalone like Quest, Pico, Focus 3, Steam Frame has no desktop mode, the headset IS the screen
    // F8 is off there so dont offer mode-swap UI
    public static bool IsStandalone => HeadsetDeviceMode.IsHeadset;

    // polled key state, a focused Control can swallow the F8 event before _Input or _UnhandledInput, bloody godot -xlinka
    private bool _f8WasDown;
    private bool _f9WasDown;
    public override void _Process(double delta)
    {
        using var godotSideCost = global::Lumora.Godot.Hooks.GodotSideCost.Time("XRModeManager");
        if (!_initialized) return;
        if (IsStandalone)
        {
            // Linux headsets can start the app before the runtime is ready so automatic retry still needed, bloody annoying
            if (!IsVRActive)
                WatchForHeadset(delta);
            return;
        }

        bool f8Down = global::Godot.Input.IsKeyPressed(global::Godot.Key.F8);
        if (f8Down && !_f8WasDown)
        {
            LumoraLogger.Debug($"XRModeManager: F8 polled (IsVRActive={IsVRActive}, queuing toggle)");
            ToggleMode();
        }
        _f8WasDown = f8Down;

        bool f9Down = global::Godot.Input.IsKeyPressed(global::Godot.Key.F9);
        if (f9Down && !_f9WasDown)
            RetryVR();
        _f9WasDown = f9Down;

        // a switch that was already running when the runtime left gets its desktop switch once it is done - xlinka
        if (RuntimeGone && IsVRActive)
            QueueDesktopAfterRuntimeLeft();

        if (IsVRActive)
        {
            SyncDesktopMirrorCamera();
            if (_cheapMirrorApplied && GetViewport() is { } window && window.GetVisibleRect().Size != _mirrorSizeApplied)
            {
                _mirrorSizeApplied = window.GetVisibleRect().Size;
                ViewportQuality.ApplyDesktopMirrorDefaults(window);
            }
        }
        else
            WatchForHeadset(delta);
        UpdateMonitorView(IsVRActive);
    }

    // Probe on a worker and initialize on main when a headset is found. Unknown probe results fall back to less frequent initialization attempts. - xlinka
    // Automatic probing must not override an F8 switch. - xlinka
    private const float HeadsetProbeIntervalSeconds = 4f;
    // a probe that cant ask falls back to Initialize() on main, spaced out up to this so a machine that never gets a
    // headset doesnt stutter every four seconds for the whole run
    private const float BlindProbeMaxSeconds = 30f;
    private float _headsetProbeTimer;
    private float _blindProbeInterval = HeadsetProbeIntervalSeconds;
    private int _probesSinceRuntimeRead;
    private Task<OpenXRHeadsetProbe.Answer>? _headsetProbe;
    private bool _autoVrAllowed = true;
    private bool _autoVrFailureLogged;

    private void WatchForHeadset(double delta)
    {
        if (!_autoVrAllowed || _switching || _toggleQueued || RuntimeGone)
            return;

        if (_headsetProbe != null)
        {
            if (!_headsetProbe.IsCompleted)
                return;
            var answer = _headsetProbe.IsCompletedSuccessfully ? _headsetProbe.Result : OpenXRHeadsetProbe.Answer.Unknown;
            _headsetProbe = null;
            if (answer is OpenXRHeadsetProbe.Answer.NoServer or OpenXRHeadsetProbe.Answer.NoHeadset)
            {
                _blindProbeInterval = HeadsetProbeIntervalSeconds;
                return;
            }
            if (answer == OpenXRHeadsetProbe.Answer.Unknown)
                _blindProbeInterval = System.Math.Min(_blindProbeInterval * 2f, BlindProbeMaxSeconds);
            // a runtime can say headset and still fail godots Initialize, Virtual Desktop does with only its streamer
            // up, and that was 40 ms on main every 4 s. a headset answer that failed spaces out like a blind probe
            // till the answer changes -xlinka
            if (!TryEnterVrAfterLaunch() && answer == OpenXRHeadsetProbe.Answer.Headset)
                _blindProbeInterval = System.Math.Min(_blindProbeInterval * 2f, BlindProbeMaxSeconds);
            return;
        }

        _headsetProbeTimer += (float)delta;
        if (_headsetProbeTimer < HeadsetProbeIntervalSeconds)
            return;

        var xrInterface = XRServer.FindInterface("OpenXR");
        if (xrInterface == null || xrInterface.IsInitialized())
        {
            _headsetProbeTimer = 0f;
            return;
        }

        // the runtime list is read on the worker too, reg.exe is a process start. every fourth probe re-reads it so a
        // runtime switched in SteamVR settings while we wait gets asked
        bool reread = ++_probesSinceRuntimeRead >= 4;
        if (reread)
            _probesSinceRuntimeRead = 0;
        bool skipServerCheck = IsStandalone || Lumora.Core.WinePlatform.IsWine;
        bool blind = _blindProbeInterval > HeadsetProbeIntervalSeconds;
        if (blind && _headsetProbeTimer < _blindProbeInterval)
            return;
        _headsetProbeTimer = 0f;
        _headsetProbe = Task.Run(() =>
        {
            if (reread)
                OpenXRRuntimeReport.Invalidate();
            return OpenXRHeadsetProbe.Ask(ProbeCandidates(), skipServerCheck);
        });
    }

    // worker thread. SteamVR first when it is running, the same order the steering below tries
    private static System.Collections.Generic.List<string> ProbeCandidates()
    {
        var list = new System.Collections.Generic.List<string>();
        var active = OpenXRRuntimeReport.ActivePath;
        foreach (var path in OpenXRRuntimeReport.AvailablePaths)
        {
            if (OpenXRRuntimeReport.Classify(path) == OpenXRRuntimeReport.RuntimeKind.SteamVR
                && !string.Equals(path, active, StringComparison.OrdinalIgnoreCase)
                && System.Diagnostics.Process.GetProcessesByName("vrserver") is { Length: > 0 } servers)
            {
                foreach (var server in servers)
                    server.Dispose();
                list.Add(path);
                break;
            }
        }
        if (!string.IsNullOrWhiteSpace(active))
            list.Add(active);
        return list;
    }

    private bool TryEnterVrAfterLaunch()
    {
        var xrInterface = XRServer.FindInterface("OpenXR");
        if (xrInterface == null || xrInterface.IsInitialized())
            return true;

        var openXRInterface = xrInterface as OpenXRInterface;
        ViewportQuality.ConfigureOpenXRBeforeInitialize(openXRInterface);

        // join a running SteamVR first, same as at launch, so it doesn't get closed under the user
        bool steered = OpenXRRuntimeReport.SteerToRunningSteamVR();
        bool ok;
        try { ok = xrInterface.Initialize(); }
        catch { ok = false; }

        if (!ok && steered && OpenXRRuntimeReport.Unsteer())
        {
            try { ok = xrInterface.Initialize(); }
            catch { ok = false; }
        }
        else if (!ok && OpenXRRuntimeReport.SteerToRunningSteamVR())
        {
            LumoraLogger.Log("XRModeManager: the active OpenXR runtime has no headset but SteamVR is running; asking SteamVR instead");
            try { ok = xrInterface.Initialize(); }
            catch { ok = false; }
        }

        if (!ok)
        {
            if (!_autoVrFailureLogged)
            {
                _autoVrFailureLogged = true;
                LumoraLogger.Log("XRModeManager: a VR runtime is running but still reports no headset; " +
                                 "watching for one. " + OpenXRRuntimeReport.DiagnoseNoHeadset());
            }
            return false;
        }

        // active runtime may have been switched while we waited, drop the cached read
        OpenXRRuntimeReport.Invalidate();
        _autoVrFailureLogged = false;
        _blindProbeInterval = HeadsetProbeIntervalSeconds;
        LumoraLogger.Log("XRModeManager: a headset appeared after launch; entering VR.");
        SwitchToVR();
        return true;
    }


    //  PUBLIC TOGGLE API


    // safe to call from any thread / signal
    public void ToggleMode()
    {
        QueueModeSwitch(!IsVRActive);
    }

    public void SwitchToDesktop()
    {
        QueueModeSwitch(false);
    }

    // OpenXR session normally comes up at boot in LumoraEngineRunner.PhaseXRDetection
    // if not, --desktop launch or a late runtime, this tries Initialize() once and drops back to desktop if it still fails
    public void SwitchToVR()
    {
        QueueModeSwitch(true);
    }

    public void RetryVR()
    {
        if (!_initialized)
            return;

        if (IsStandalone)
        {
            LumoraLogger.Log("XRModeManager: F9 ignored - standalone headset is always in VR.");
            return;
        }

        if (IsVRActive)
        {
            LumoraLogger.Log("XRModeManager: F9 ignored - already in VR.");
            return;
        }

        if (RuntimeGone)
        {
            LogRuntimeGone();
            return;
        }

        var xrInterface = XRServer.FindInterface("OpenXR");
        if (xrInterface == null)
        {
            LumoraLogger.Warn("XRModeManager: F9 - no OpenXR interface in this process. A runtime has to be "
                            + "installed and running BEFORE the game starts; plugging in a headset cannot "
                            + "create one. Staying on desktop.");
            return;
        }

        LumoraLogger.Log($"XRModeManager: F9 - re-detecting XR (sessionUp={xrInterface.IsInitialized()}). "
                       + "Attempting to enter VR.");
        SwitchToVR();
    }

    private void QueueModeSwitch(bool targetVR)
    {
        if (!_initialized)
            return;

        if (IsStandalone && !targetVR)
        {
            LumoraLogger.Warn("XRModeManager: Desktop mode is not available on standalone XR devices.");
            return;
        }

        if (targetVR == IsVRActive)
            return;

        if (targetVR && RuntimeGone)
        {
            LogRuntimeGone();
            return;
        }

        if (_switching || _toggleQueued)
        {
            LumoraLogger.Debug("XRModeManager: Mode switch already queued or active; ignoring duplicate request.");
            return;
        }

        var now = Time.GetTicksMsec();
        if (_lastSwitchMsec != 0 && now - _lastSwitchMsec < SwitchCooldownMsec)
        {
            LumoraLogger.Log("XRModeManager: Mode switch ignored; renderer is still settling from the last switch.");
            return;
        }

        _queuedVRTarget = targetVR;
        _toggleQueued = true;
        LumoraLogger.Debug($"XRModeManager: Queued {(targetVR ? "Desktop -> VR" : "VR -> Desktop")} switch.");
        CallDeferred(nameof(ProcessQueuedModeSwitch));
    }

    // LumoraEngineRunner let go of a runtime that ended the session. the window carries on in desktop mode with its
    // own vsync and frame cap, the world and its session stay as they are - xlinka
    public void RuntimeLeft()
    {
        if (!_initialized || RuntimeGone)
            return;
        RuntimeGone = true;
        if (IsVRActive)
            QueueDesktopAfterRuntimeLeft();
        else
            ApplyRenderingMode(false);
    }

    // past the cooldown, a lost headset doesn't wait on the last switch settling - xlinka
    private void QueueDesktopAfterRuntimeLeft()
    {
        if (!_initialized || _switching || _toggleQueued)
            return;
        _queuedVRTarget = false;
        _toggleQueued = true;
        CallDeferred(nameof(ProcessQueuedModeSwitch));
    }

    private void LogRuntimeGone()
    {
        if (_runtimeGoneLogged)
            return;
        _runtimeGoneLogged = true;
        LumoraLogger.Log("XRModeManager: the headset runtime ended this run's VR session; restart the game to use VR again.");
    }

    private async void ProcessQueuedModeSwitch()
    {
        if (!_toggleQueued)
            return;

        var targetVR = _queuedVRTarget ?? !IsVRActive;
        _queuedVRTarget = null;
        _toggleQueued = false;

        if (!_initialized || _switching || targetVR == IsVRActive)
            return;

        _switching = true;
        var switched = false;

        try
        {
            await WaitProcessFrames(1);
            switched = targetVR
                ? await SwitchToVRInternalAsync()
                : await SwitchToDesktopInternalAsync();
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"XRModeManager: Unexpected mode switch error. ({ex.Message})");
            if (targetVR)
                await RecoverDesktopAfterFailedVRSwitchAsync();
        }
        finally
        {
            if (switched)
                _lastSwitchMsec = Time.GetTicksMsec();

            _switching = false;
        }
    }

    private async Task<bool> SwitchToDesktopInternalAsync()
    {
        if (!IsVRActive)
            return false;

        LumoraLogger.Debug("XRModeManager: Switching to Desktop mode...");

        ApplyRenderingMode(false);
        _headOutput?.NotifyVRActiveChanged(false);
        _headOutput?.SwitchOutputType(HeadOutput.OutputType.Screen);
        await WaitProcessFrames(1);

        SetupDesktopInput();
        await WaitProcessFrames(1);

        IsVRActive = false;

        LumoraLogger.Log("XRModeManager: Desktop mode active. Press F8 to switch back to VR.");
        ModeChanged?.Invoke(false);
        return true;
    }

    private async Task<bool> SwitchToVRInternalAsync()
    {
        if (IsVRActive)
            return false;

        LumoraLogger.Debug("XRModeManager: Switching to VR mode...");

        try
        {
            var xrInterface = XRServer.FindInterface("OpenXR");
            if (xrInterface == null)
            {
                LumoraLogger.Warn("XRModeManager: OpenXR interface not found. Is a VR runtime running? Switch aborted.");
                return false;
            }

            var openXRInterface = xrInterface as OpenXRInterface;
            ViewportQuality.ConfigureOpenXRBeforeInitialize(openXRInterface, LumoraLogger.Log);

            if (!_xrAvailable)
                LumoraLogger.Debug("XRModeManager: OpenXR capability not established yet; checking runtime now.");

            // recovery path, the session is normally already up from PhaseXRDetection
            if (!xrInterface.IsInitialized())
            {
                LumoraLogger.Debug("XRModeManager: OpenXR session not yet initialized; attempting Initialize()...");
                bool ok = false;
                try { ok = xrInterface.Initialize(); }
                catch (Exception initEx)
                {
                    LumoraLogger.Error($"XRModeManager: OpenXR.Initialize() threw an exception: {initEx.Message}");
                }

                if (!ok)
                {
                    LumoraLogger.Warn("XRModeManager: OpenXR.Initialize() failed. " +
                        "Check the active OpenXR runtime in Windows matches your headset. Switch aborted.");
                    return false;
                }
            }

            _xrAvailable = true;

            XRServer.PrimaryInterface = xrInterface;

            if (!AndroidDeviceMode.IsHeadset)
                DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
            _vrDriver?.InitializeVR();
            _vrDriver?.FindXRNodes(GetTree()?.Root);

            TeardownDesktopInput();
            await WaitProcessFrames(1);

            // a flat start's stereo variants build before the world reaches the eyes, see StereoHold - xlinka
            StereoHold.Begin(_xrCamera);
            ApplyRenderingMode(true);
            _headOutput?.NotifyVRActiveChanged(true);
            _headOutput?.SwitchOutputType(HeadOutput.OutputType.VR);
            await WaitProcessFrames(1);

            IsVRActive = true;

            LumoraLogger.Log("XRModeManager: VR mode active. Press F8 to return to Desktop.");
            ModeChanged?.Invoke(true);
            return true;
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"XRModeManager: Unexpected error during VR switch, staying in Desktop mode. ({ex.Message})");
            await RecoverDesktopAfterFailedVRSwitchAsync();
            return false;
        }
    }

    private async Task RecoverDesktopAfterFailedVRSwitchAsync()
    {
        try
        {
            ApplyRenderingMode(false);
            _headOutput?.NotifyVRActiveChanged(false);
            _headOutput?.SwitchOutputType(HeadOutput.OutputType.Screen);
            await WaitProcessFrames(1);

            if (_desktopInput == null || !GodotObject.IsInstanceValid(_desktopInput))
                SetupDesktopInput();

            IsVRActive = false;
            // the switch had already turned window vsync off for the headset, the desktop settings go back on here
            // same as after F8 - xlinka
            ModeChanged?.Invoke(false);
        }
        catch
        {
            // nothing to do, the switch failure is already logged
        }
    }

    private async Task WaitProcessFrames(int frameCount)
    {
        var tree = GetTree();
        if (tree == null)
            return;

        for (var i = 0; i < frameCount; i++)
            await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
    }



    //  INPUT PROVIDER SETUP / TEARDOWN


    private void ApplyRenderingMode(bool vrActive)
    {
        var rootViewport = GetViewport();
        var xrViewport = ResolveXRViewport(GetTree()?.CurrentScene);

        if (rootViewport != null)
        {
            xrViewport ??= rootViewport;
            bool sessionActive = IsOpenXRSessionActive();
            // configure only when attaching a session. reapplying quality setters on a live headset recreates render
            // buffers even if the viewport stays stereo, shit -xlinka
            if (sessionActive && (vrActive || xrViewport != rootViewport) && !xrViewport.UseXR)
                ViewportQuality.ConfigureOpenXRAfterInitialize(
                    XRServer.FindInterface("OpenXR") as OpenXRInterface, xrViewport, LumoraLogger.Log);
            XRViewportLayout.ApplySessionState(rootViewport, xrViewport, sessionActive, vrActive);
            // with the session up and nothing drawing to the headset the engine stops waiting on its frames, F8 back
            // starts them again. an engine without the call skips this - xlinka
            bool rest = sessionActive && !vrActive;
            if (XRServer.FindInterface("OpenXR") is { } xr && xr.HasMethod(FrameLoopIdleMethod))
                xr.Call(FrameLoopIdleMethod, rest);
            else
                rest = false;
            FrameLoopResting = rest;
        }

        if (_xrOrigin != null && GodotObject.IsInstanceValid(_xrOrigin))
            _xrOrigin.Visible = true;

        var camerasShareViewport = CamerasShareViewport();

        if (vrActive)
        {
            _vrDriver?.SetModeActive(true);

            if (camerasShareViewport && _mainCamera != null && GodotObject.IsInstanceValid(_mainCamera))
                _mainCamera.Current = false;

            if (_xrCamera != null && GodotObject.IsInstanceValid(_xrCamera))
                _xrCamera.MakeCurrent();
            else
                LumoraLogger.Warn("XRModeManager: Cannot make XR camera current - %XRCamera3D is missing.");

            if (!camerasShareViewport)
            {
                if (_mainCamera != null && GodotObject.IsInstanceValid(_mainCamera))
                    _mainCamera.MakeCurrent();
                SetDesktopMirrorQuality(true);
                SyncDesktopMirrorCamera();
            }
            UpdateMonitorView(true);
        }
        else
        {
            UpdateMonitorView(false);
            SetDesktopMirrorQuality(false);
            _spectatorMirrorLogShown = false;
            _vrDriver?.SetModeActive(false);

            if (camerasShareViewport && _xrCamera != null && GodotObject.IsInstanceValid(_xrCamera))
                _xrCamera.Current = false;

            if (_mainCamera != null && GodotObject.IsInstanceValid(_mainCamera))
                _mainCamera.MakeCurrent();
            else
                LumoraLogger.Warn("XRModeManager: Cannot make desktop camera current - %DesktopCamera is missing.");

            if (!camerasShareViewport && _xrCamera != null && GodotObject.IsInstanceValid(_xrCamera))
                _xrCamera.MakeCurrent();
        }
    }

    private Viewport ResolveXRViewport(Node? sceneRoot = null)
    {
        if (_xrViewport != null && GodotObject.IsInstanceValid(_xrViewport))
            return _xrViewport;

        if (_xrCamera != null && GodotObject.IsInstanceValid(_xrCamera) && _xrCamera.IsInsideTree())
        {
            _xrViewport = _xrCamera.GetViewport();
            if (_xrViewport != null)
                return _xrViewport;
        }

        if (_xrOrigin != null && GodotObject.IsInstanceValid(_xrOrigin) && _xrOrigin.IsInsideTree())
        {
            _xrViewport = _xrOrigin.GetViewport();
            if (_xrViewport != null)
                return _xrViewport;
        }

        sceneRoot ??= GetTree()?.CurrentScene!;
        _xrViewport = sceneRoot?.GetNodeOrNull<SubViewport>("%XRViewport")!;
        return _xrViewport!;
    }

    private bool IsOpenXRSessionActive()
    {
        return _xrAvailable && XRServer.FindInterface("OpenXR")?.IsInitialized() == true;
    }

    private bool CamerasShareViewport()
    {
        if (_mainCamera == null || _xrCamera == null)
            return false;

        if (!GodotObject.IsInstanceValid(_mainCamera) || !GodotObject.IsInstanceValid(_xrCamera))
            return false;

        return _mainCamera.GetViewport() == _xrCamera.GetViewport();
    }

    // OpenXR may draw only part of the eye swapchains, attaching those shows stale edge pixels and fights resize, no
    // fucking thanks -xlinka
    private MonitorPresentation? _monitorPresentation;

    // true when the window shows a camera feed instead of the view this frame
    public static bool FeedOnWindow { get; private set; }

    private void UpdateMonitorView(bool vrActive)
    {
        if (IsStandalone || OS.HasFeature("android"))
            return;
        var root = GetTree()?.Root;
        if (root == null)
            return;
        RestWhileMinimised(root);

        bool separate = _xrViewport is SubViewport && GodotObject.IsInstanceValid(_xrViewport) && !CamerasShareViewport();
        bool room = vrActive ? separate : Lumora.Core.Engine.Current?.InputInterface?.IsDashboardOpen != true;
        // only once the feed has a picture drawn since it started filming. a camera that was off still holds its last
        // shot and the window would flash it for a few frames -xlinka
        var feed = room && !EyedropperArmed()
            && Lumora.Core.Photos.DesktopFeed.Shown?.Hook is Lumora.Godot.Hooks.RenderTextureHook { PictureCurrent: true } hook
            ? hook.FilmViewport
            : null;
        bool showFeed = feed != null && GodotObject.IsInstanceValid(feed);
        if (showFeed && _monitorPresentation == null)
        {
            _monitorPresentation = new MonitorPresentation { Name = "MonitorCameraFeed" };
            AddChild(_monitorPresentation);
        }
        _monitorPresentation?.ShowFeed(showFeed ? feed!.GetTexture() : null);
        FeedOnWindow = showFeed;

        // in VR the window shows the headset's own left eye, copied by the engine after the eyes draw, instead of
        // rendering the scene a second time from a camera on the head. the eyedropper keeps the window's own render,
        // it reads the scene through it -xlinka
        bool eye = vrActive && separate && !showFeed && !EyedropperArmed() && EyeMirror.Supported;
        if (eye && _eyeMirror == null)
        {
            _eyeMirror = new EyeMirror { Name = "EyeMirror" };
            AddChild(_eyeMirror);
        }
        if (eye)
            _eyeMirror!.ShowFrom(_xrViewport, _xrCamera);
        else
            _eyeMirror?.Stop();
        bool eyeShowing = _eyeMirror?.Showing == true;

        // the feed and the eye only need the canvas. otherwise the spectator camera renders the whole window every
        // frame, also after F8, feed removal, resize and eyedropper use
        bool canvasOnly = showFeed || eyeShowing;
        if (root.Disable3D != canvasOnly)
            root.Disable3D = canvasOnly;
    }

    private EyeMirror? _eyeMirror;

    // a minimised window shows nothing, but with a headset session up Godot keeps drawing every frame and handing the
    // window its picture. minimised it has no pictures to take one, so each frame waited for the graphics card to go
    // idle and then rebuilt them, 423,587 rebuilds in one player's evening, issue 456. the window's own view rests
    // until it is back, the eyes draw in their own viewport and carry on. not when the eyes are the window's - xlinka
    private bool _windowResting;

    private void RestWhileMinimised(Window root)
    {
        bool rest = !root.UseXR && !DisplayServer.WindowCanDraw();
        if (rest == _windowResting)
            return;
        _windowResting = rest;
        RenderingServer.ViewportSetUpdateMode(root.GetViewportRid(),
            rest ? RenderingServer.ViewportUpdateMode.Disabled : RenderingServer.ViewportUpdateMode.WhenVisible);
        LumoraLogger.Log(rest
            ? "Window: minimised, its own view rests until it is back"
            : "Window: back from minimised, its own view draws again");
    }

    // the eyes' viewport, the window's own when they share one
    public Viewport? HeadsetViewport => _xrViewport != null && GodotObject.IsInstanceValid(_xrViewport) ? _xrViewport : null;

    public override void _ExitTree()
    {
        if ((_monitorPresentation is { Visible: true } || _eyeMirror?.Showing == true) && GetTree()?.Root is { } root)
            root.Disable3D = false;
        if (_windowResting && GetTree()?.Root is { } window)
        {
            _windowResting = false;
            RenderingServer.ViewportSetUpdateMode(window.GetViewportRid(), RenderingServer.ViewportUpdateMode.WhenVisible);
        }
        base._ExitTree();
    }

    private static bool EyedropperArmed()
        => Lumora.Core.Components.ColorPickerPanel.ActiveSampler is { IsSampling: true } panel && !panel.IsDestroyed;

    // desktop quality prefs survive mode changes, XR and its mirror own quality while active
    private void SetDesktopMirrorQuality(bool on)
    {
        var root = GetViewport();
        if (root == null)
            return;

        if (on)
        {
            if (_cheapMirrorApplied)
                return;
            _savedScalingMode = root.Scaling3DMode;
            _savedScalingScale = root.Scaling3DScale;
            _savedMsaa = root.Msaa3D;
            _savedScreenSpaceAA = root.ScreenSpaceAA;
            _savedTaa = root.UseTaa;
            ViewportQuality.ApplyDesktopMirrorDefaults(root);
            _mirrorSizeApplied = root.GetVisibleRect().Size;
            _cheapMirrorApplied = true;
            LumoraLogger.Debug("XRModeManager: desktop mirror held to about 720p of pixels with 2x MSAA while VR is active.");
            return;
        }

        if (!_cheapMirrorApplied)
            return;
        root.Scaling3DMode = _savedScalingMode;
        root.Scaling3DScale = _savedScalingScale;
        root.Msaa3D = _savedMsaa;
        root.ScreenSpaceAA = _savedScreenSpaceAA;
        root.UseTaa = _savedTaa;
        _cheapMirrorApplied = false;
    }

    private void SyncDesktopMirrorCamera()
    {
        if (_mainCamera == null || _xrCamera == null)
            return;

        if (!GodotObject.IsInstanceValid(_mainCamera) || !GodotObject.IsInstanceValid(_xrCamera))
            return;

        if (!_mainCamera.IsInsideTree() || !_xrCamera.IsInsideTree())
            return;

        if (_mainCamera.GetViewport() == _xrCamera.GetViewport())
            return;

        _mainCamera.GlobalTransform = _xrCamera.GlobalTransform;
        _mainCamera.Near = _xrCamera.Near;
        _mainCamera.Far = _xrCamera.Far;
        if (float.IsFinite(_xrCamera.Fov))
            _mainCamera.Fov = Mathf.Clamp(_xrCamera.Fov, 1f, 179f);

        if (!_mainCamera.Current)
            _mainCamera.MakeCurrent();

        if (!_spectatorMirrorLogShown)
        {
            LumoraLogger.Debug("XRModeManager: DesktopCamera is mirroring XRCamera3D for the monitor view.");
            _spectatorMirrorLogShown = true;
        }
    }

    private void SetupDesktopInput()
    {
        FreeIfValid(ref _desktopInput);
        FreeIfValid(ref _desktopCamera);

        _desktopInput = new DesktopInput();
        _desktopInput.Name = "DesktopInput";
        AddChild(_desktopInput);
        _desktopInput.SetCamera(_mainCamera);

        _desktopCamera = new DesktopCameraController();
        _desktopCamera.Name = "DesktopCameraController";
        AddChild(_desktopCamera);
        _desktopCamera.Initialize(_engine, _headOutput);

        LumoraLogger.Debug("XRModeManager: Desktop input providers ready (F5=third-person, F6=free-cam)");
    }

    public void EnableTouchControls(GodotMouseDriver mouseDriver)
    {
        if (!AndroidDeviceMode.IsPhone || IsVRActive) return;
        var layer = new CanvasLayer { Name = "TouchControlsLayer", Layer = 110 };
        var controls = new TouchControls { Name = "TouchControls" };
        controls.Initialize(_inputInterface, mouseDriver, _desktopCamera);
        layer.AddChild(controls);
        AddChild(layer);
        _inputInterface.RegisterInputDriver(controls);
    }

    private void TeardownDesktopInput()
    {
        FreeIfValid(ref _desktopInput);
        FreeIfValid(ref _desktopCamera);
        LumoraLogger.Debug("XRModeManager: Desktop input providers removed");
    }




    private static void FreeIfValid<T>(ref T node) where T : Node
    {
        if (node != null && GodotObject.IsInstanceValid(node))
            node.QueueFree();   // deferred, safe to call from any callback
        node = null!;
    }
}
