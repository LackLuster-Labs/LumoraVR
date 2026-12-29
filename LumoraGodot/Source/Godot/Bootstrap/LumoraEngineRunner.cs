// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Godot;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Input;
using Lumora.Core.Math;
using Lumora.Nexus.Transport.LNL;
using Lumora.Core.Networking.Sync;
#if GODOT_PC
using Lumora.Godot.Networking.Transports.Steam;
#endif
using Lumora.Core.Components.Meshes;
using Lumora.Core.Templates;
using Lumora.Source.Godot.Input.Drivers;
using Lumora.Godot.Hooks;
using Lumora.Source.Godot.Rendering;
using Lumora.Source.Godot.UI;
using Lumora.Source.Input;
using Lumora.Source.UI;
using Lumora.Godot.Input;
using Lumora.Godot.Debug;
using Lumora.Nexus.Transport;
using LumoraLogger = Lumora.Core.Logging.Logger;

using ThreadingMutex = System.Threading.Mutex;
using InspectorInputHandler = Lumora.Source.Input.InspectorInputHandler;

namespace Lumora.Source.Godot.Bootstrap;

public partial class LumoraEngineRunner : Node
{
    private const string DebugFlag = LaunchArgs.DebugFlag;
    private const string DebugConsoleFlag = "--Lumora-DebugConsole";
    private const string DebugConsoleScenePath = "res://Scenes/UI/Debug/DebugWindow.tscn";
    private const string DebugConsoleMutexName = "Lumora.DebugConsole.SingleInstance";
    private const double DebugPerfSendIntervalSec = 0.25;
    private const double DebugMemorySendIntervalSec = 0.5;

    // CONFIGURATION
    [Export] public bool VerboseInit { get; set; } = false;
    [Export] public bool DumpSceneTreeOnReady { get; set; } = false;
    [Export] public bool AutoHostLocalHome { get; set; } = true;
    [Export] public bool AutoConnectLocalHome { get; set; } = true;
    [Export] public int LocalHomePort { get; set; } = 44844;
    [Export] public int MaximumXrRefreshRate { get; set; } = 90;
    private const float StandaloneMaxRefreshRate = 72f;

    // CORE SYSTEMS
    private Lumora.Core.Engine _engine = null!;
    private readonly Lumora.Source.Godot.UI.SoundArrows _soundArrows = new();
    private HeadOutput _headOutput = null!;
    private Lumora.Source.Godot.UI.DashScreenOverlay _dashOverlay = null!;
    private Lumora.Source.Godot.UI.ChatBoxOverlay _chatOverlay = null!;
    private Lumora.Source.Godot.UI.NoticeOverlay _noticeOverlay = null!;
    private Lumora.Source.Godot.UI.WorldLoadOverlay _loadingOverlay = null!;
    private SystemInfoHook _systemInfoHook = null!;
    private InputInterface _inputInterface = null!;
    private LoadingScreen _loadingScreen = null!;

    // INPUT DRIVERS
    private GodotMouseDriver _mouseDriver = null!;
    private GodotKeyboardDriver _keyboardDriver = null!;
    private GodotGamepadDriver _gamepadDriver = null!;
    private GodotVRDriver _vrDriver = null!;
    private SRanipalDriver? _sranipalDriver;
    private VrcFaceTrackingDriver? _vrcFaceTrackingDriver;
    private PimaxEyeDriver? _pimaxEyeDriver;
    private SlimeVrDriver? _slimeVrDriver;
    private PicoMotionTrackerDriver? _picoMotionTrackerDriver;
    private ClipboardImporter _clipboardImporter = null!;
    private LocalDB _localDB = null!;
    private InspectorInputHandler _inspectorInputHandler = null!;
    private DebugUdpSender? _debugUdpSender;
    private readonly PhysicsStepPacer _stepPacer = new();

    // STATE
    private bool _engineInitialized = false;
    private bool _shutdownRequested = false;
    private bool _missingInputInterfaceWarned = false;
    private double _debugPerfTimer;
    private double _debugMemoryTimer;
    private double _debugRenderProfileTimer;
    private double _debugFrameTimer;
    private double _debugNetworkTimer;
    private readonly List<Lumora.Core.UpdateManager.ProfileEntry> _profByTypeBuffer = new();
    private readonly List<Lumora.Core.UpdateManager.ProfileEntry> _profBySlotBuffer = new();
    private InitializationPhase _currentPhase = InitializationPhase.EnvironmentSetup;
    // Auto = detect a headset every launch, fall back to Desktop
    private XrLaunchMode _xrLaunchMode = XrLaunchMode.Auto;

    // F8 switches Desktop/VR at runtime through XRModeManager
    private XRModeManager _xrModeManager = null!;
    private ThreadingMutex? _debugConsoleInstanceMutex;
    private bool _ownsDebugConsoleLock;
    private OpenXRInterface _openXRInterface = null!;
    private bool _openXRSignalsConnected;
    private bool _xrIsFocused;
    private static readonly Dictionary<Type, long> ComponentMemoryEstimateCache = new();

    // SCENE REFERENCES
    private Node3D _inputRoot = null!;
    private Camera3D _mainCamera = null!;
    private Camera3D? _xrEyeCamera;
    private uint _eyesSkipFilmedAlone;
    private Viewport _xrViewport = null!;

    // standalone = XR on the ROOT viewport, desktop = SubViewport so the monitor shows the DesktopCamera mirror
    // Pico 4 at 1.3x, root 13.3 ms GPU, flat 72 fps. SubViewport 12.2 ms, 62 fps, Android cant disable vsync so the root
    // windows present blocks on the flat display, ffs. --xr-subviewport and --xr-root force either path
    // desktop root = Virtual Desktop swapchain RUNTIME_FAILURE, dark headset. window shows the XR SubViewport's left eye -xlinka
    private static bool UseRootViewportForXr
        => XRViewportLayout.UseRootViewport;
    private bool _vrInitializedAtBoot;
    private double _discordPresenceTimer;
    private double _refreshRatePollTimer;

    private static Lumora.Core.Assets.FrameSheet? DecodeAnimatedWithGodot(byte[] encoded, int cap)
    {
        if (!Lumora.Core.Assets.WebpStill.TryExtractFrames(encoded, out int canvasWidth, out int canvasHeight, out var list) || list.Count == 0
            || canvasWidth <= 0 || canvasHeight <= 0)
            return null;

        var sheet = Lumora.Core.Assets.FrameSheet.Builder.Begin(canvasWidth, canvasHeight, list.Count, cap);
        if (sheet == null)
            return null;

        var clear = new Color(0f, 0f, 0f, 0f);
        using var canvas = Image.CreateEmpty(canvasWidth, canvasHeight, false, Image.Format.Rgba8);
        canvas.Fill(clear);

        Rect2I previousRect = default;
        bool previousDispose = false;
        for (int i = 0; i < list.Count; i++)
        {
            var frame = list[i];
            if (previousDispose)
                canvas.FillRect(previousRect, clear);

            using (var picture = new Image())
            {
                if (picture.LoadWebpFromBuffer(frame.Still) == Error.Ok)
                {
                    if (picture.GetFormat() != Image.Format.Rgba8)
                        picture.Convert(Image.Format.Rgba8);
                    var source = new Rect2I(0, 0, picture.GetWidth(), picture.GetHeight());
                    var at = new Vector2I(frame.X, frame.Y);
                    if (frame.BlendAlpha)
                        canvas.BlendRect(picture, source, at);
                    else
                        canvas.BlitRect(picture, source, at);
                }
            }

            previousRect = new Rect2I(frame.X, frame.Y, frame.Width, frame.Height);
            previousDispose = frame.DisposeToBackground;
            sheet.Add(i, sheet.Wants(i) ? canvas.GetData() : null, frame.DurationMs);
        }

        return sheet.Finish();
    }

    private static byte[]? DecodeImageWithGodot(byte[] encoded, out int width, out int height)
    {
        width = 0;
        height = 0;
        if (encoded == null || encoded.Length == 0)
            return null;

        using var image = new Image();
        var error = Lumora.Godot.Helpers.GodotImageLoader.Load(image, encoded);
        if (error != Error.Ok)
            return null;

        // KTX and DDS come in block-compressed, the engine side needs scannable bytes and Convert flat out refuses a
        // compressed source
        // Decompress needs the matching decoder in this build, failure = unreadable not a crash
        if (image.IsCompressed() && image.Decompress() != Error.Ok)
            return null;

        if (image.GetFormat() != Image.Format.Rgba8)
            image.Convert(Image.Format.Rgba8);
        if (image.HasMipmaps())
            image.ClearMipmaps();

        width = image.GetWidth();
        height = image.GetHeight();
        return Lumora.Godot.Helpers.GodotImageLoader.PixelsOf(image);
    }

    // godot's push error builds a managed stack trace with file and line for the editor's error list, the first one in a
    // process loads the pdb readers and froze every client for 1 to 17 s, outside the editor it prints plain -xlinka
    private bool _errorsToEditor;

    private void LogCallback(LumoraLogger.LogLevel level, String message)
    {
        switch (level)
        {
            case LumoraLogger.LogLevel.ERROR:
                if (_errorsToEditor)
                    GD.PushError(message);
                else
                    GD.PrintErr("ERROR: " + message);
                break;
            case LumoraLogger.LogLevel.WARN:
                GD.Print("WARNING: " + message);
                break;
            default:
                GD.Print(message);
                break;
        }
    }
    private enum InitializationPhase
    {
        EnvironmentSetup,
        XRDetection,
        HeadOutputCreation,
        EngineCoreInit,
        SystemIntegration,
        UserspaceSetup,
        Ready
    }

    // defaults to desktop to avoid launching OpenXR runtimes unexpectedly
    private enum XrLaunchMode
    {
        Desktop,
        Auto,
        Vr
    }

    private double _hostDiscordMs;

    // the server build, or --dev-server from the editor. every switch below that reads this only acts in server mode,
    // a normal game runs exactly as before - xlinka
    private bool _serverMode;

    public override void _Ready()
    {
        if (DiscordManager.ExitAfterHandoff)
            return;
        _errorsToEditor = OS.HasFeature("editor");
        // the data folder setup already said why and quit, nothing here may start on a folder that isn't pinned - xlinka
        if (ServerBoot.WindowlessGame)
            return;
        _serverMode = ServerBoot.Active;
        if (_serverMode)
        {
            if (!IsHeadless())
                Console.Error.WriteLine("server mode from the editor needs --headless too, a server has no window");
            if (!IsHeadless() || !ServerBoot.ConfigOk())
            {
                GetTree().Quit(ServerBoot.ConfigFailed);
                return;
            }
            ServerBoot.Prepare(code => Callable.From(() => GetTree().Quit(code)).CallDeferred());
        }
        else
            LumoraLogger.LogToGameEngine += LogCallback;
        // XR allocates its first eye buffers before hook registration. Apply the device limits there too. - xlinka
        GodotHookRegistry.IdentifyDevice();
        // --local-services = services on this machine, accounts on :5000, assets on :5001, not the live ones -xlinka
        if (LaunchArgs.HasFlag("--local-services"))
        {
            Lumora.Nexus.Cloud.Cdn.ServiceConfig.UseEnvironment(Lumora.Nexus.Cloud.Cdn.ServiceEnvironment.Development);
            var services = Lumora.Nexus.Cloud.Cdn.ServiceConfig.Current;
            LumoraLogger.Log($"LumoraEngineRunner: local services, accounts at {services.ApiBase}, assets at {services.ContentBase}");
        }
        Lumora.Core.Assets.TextureVariantStore.PlatformDecoder = DecodeImageWithGodot;
        Lumora.Core.Assets.TextureVariantStore.IconDecoder = Lumora.Godot.Helpers.GodotImageLoader.DecodeIcon;
        Lumora.Core.Assets.TextureVariantStore.LosslessWebpEncoder = Lumora.Godot.Hooks.RenderTextureHook.EncodeLosslessWebp;
        Lumora.Core.Assets.TextureVariantStore.AnimatedDecoder = DecodeAnimatedWithGodot;
        Lumora.Core.Assets.TextureSourceResizer.ExrEncoder = (pixels, width, height) =>
        {
            using var image = Image.CreateFromData(width, height, false, Image.Format.Rgbah, pixels);
            return image.SaveExrToBuffer();
        };
        Lumora.Core.Networking.AssetFetcher.ResourcePackReader = Lumora.Godot.Helpers.ResourcePackReader.Read;
        // bloody Godot object picking logs in stereo and isnt part of engine-side interaction anyway -xlinka
        GetViewport().PhysicsObjectPicking = false;

        // transforms are written once per render frame and physics interpolation smears them between tick snapshots
        // the editor rewrites project.godot and can fold the setting into a junk key, for fucks sake, so enforce it here -xlinka
        GetTree().PhysicsInterpolation = false;

#if GODOT_PC
        MacAssimp.Initialize();
        if (ShouldUseSteam() && !SteamManager.Initialize())
        {
            GetTree().Quit();
            return;
        }
        // before the settings load, a Deck starts from its own defaults and Steam is the most reliable way to tell it's a Deck
        SteamDeckBridge.Initialize();
#endif

        if (!_serverMode && HasCommandLineFlag(DebugConsoleFlag))
        {
            if (!TryAcquireDebugConsoleLock())
            {
                LumoraLogger.Log("LumoraEngineRunner: Debug console already running, skipping duplicate launch");
                GetTree().Quit();
                return;
            }

            LumoraLogger.Log("LumoraEngineRunner: Starting in debug console mode");
            CallDeferred(nameof(SwitchToDebugConsoleScene));
            return;
        }

        LumoraLogger.StartupCheckpoint("LumoraEngineRunner: Starting engine bootstrap...");

        if (!ProjectSettings.GetSetting("rendering/rendering_device/pipeline_cache/enable").AsBool())
        {
            string pipelineCacheFolder = ProjectSettings.GlobalizePath("user://vulkan");
            System.Threading.Tasks.Task.Run(() => Lumora.Core.StalePipelineCache.Remove(pipelineCacheFolder));
        }
        // a minute in, below the frame's threads, so a join's disk reads come first - xlinka
        string shaderCacheFolder = ProjectSettings.GlobalizePath("user://shader_cache");
        new System.Threading.Thread(() =>
        {
            System.Threading.Thread.Sleep(60_000);
            Lumora.Core.ShaderCacheBudget.Trim(shaderCacheFolder);
        })
        { IsBackground = true, Priority = System.Threading.ThreadPriority.BelowNormal, Name = "Shader cache trim" }.Start();

        if (HasCommandLineFlag(DebugFlag))
        {
            _debugUdpSender = new DebugUdpSender();
            Lumora.Core.Input.InputInterface.ProfileReceivers = true;
            // per-slot/per-component update profiling costs a bit every frame so its only on with the debug console attached,
            // --lumora-debug -xlinka
            Lumora.Core.UpdateManager.ProfilingEnabled = true;
            HookFrameStages();
            LaunchDebugConsoleProcess();
        }

        // the server times every component type, the live view's heaviest list reads it - xlinka
        if (_serverMode)
            Lumora.Core.UpdateManager.ProfilingEnabled = true;

        _mainThreadStages = new MainThreadStages(GetTree());
        if (!_serverMode)
        {
            LumoraLogger.StartupCheckpoint("LumoraEngineRunner: Creating loading screen.");
            InitializeLoadingScreen();
        }
        LumoraLogger.StartupCheckpoint("LumoraEngineRunner: Scheduling initialization.");

        CallDeferred(MethodName.StartInitialization);
    }

    private void SwitchToDebugConsoleScene()
    {
        var result = GetTree().ChangeSceneToFile(DebugConsoleScenePath);
        if (result != Error.Ok)
        {
            LumoraLogger.Error($"DebugConsole: failed to open scene '{DebugConsoleScenePath}' ({result})");
        }
    }

    private static string? ReadCommandLineValue(string flag) => LaunchArgs.ReadValue(flag);

    private void StartServiceModes()
    {
        var client = _engine?.CDNClient;
        if (client == null)
            return;

        var publishKey = ReadCommandLineValue("--publish-builtins");
        if (!string.IsNullOrEmpty(publishKey))
        {
            var root = _engine!.ResourceRoot;
            LumoraLogger.Log($"LumoraEngineRunner: publishing built-in assets from {root}");
            _ = Task.Run(async () =>
            {
                var (published, failed) = await Lumora.Core.Assets.BuiltinAssetRegistry.PublishAsync(client, publishKey!, root,
                    line => LumoraLogger.Log($"publish: {line}"));
                LumoraLogger.Log($"LumoraEngineRunner: built-ins published: {published} ok, {failed} failed");
            });
        }
    }

    // no display server = a service, no window, no speakers, usually no sound card
    // the flag gets checked too cos the driver name only means anything once the display server is up -xlinka
    private static bool IsHeadless()
    {
        if (LaunchArgs.HasFlag("--headless"))
            return true;
        try
        {
            return DisplayServer.GetName() == "headless";
        }
        catch
        {
            return true;
        }
    }

    private static bool HasCommandLineFlag(string flag) => LaunchArgs.HasFlag(flag);

    private static IEnumerable<string> GetAllCommandLineArgs() => LaunchArgs.All();

    private static XrLaunchMode ParseXrModeValue(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return XrLaunchMode.Desktop;
        }

        return value.Trim().ToLowerInvariant() switch
        {
            "off" => XrLaunchMode.Desktop,
            "desktop" => XrLaunchMode.Desktop,
            "2d" => XrLaunchMode.Desktop,
            "auto" => XrLaunchMode.Auto,
            "on" => XrLaunchMode.Vr,
            "vr" => XrLaunchMode.Vr,
            "openxr" => XrLaunchMode.Vr,
            _ => XrLaunchMode.Desktop
        };
    }

    private static XrLaunchMode ResolveXrLaunchMode()
    {
        if (AndroidDeviceMode.IsPhone)
            return XrLaunchMode.Desktop;
        if (OS.HasFeature("android"))
            return XrLaunchMode.Vr;

        // Auto unless --desktop or --xr-mode=off is passed
        var mode = XrLaunchMode.Auto;
        var args = GetAllCommandLineArgs().ToArray();

        for (int i = 0; i < args.Length; i++)
        {
            var arg = args[i]?.Trim();
            if (string.IsNullOrWhiteSpace(arg))
            {
                continue;
            }

            var normalized = arg.ToLowerInvariant();
            if (normalized is "-desktop" or "--desktop")
            {
                mode = XrLaunchMode.Desktop;
                continue;
            }

            if (normalized is "-vr" or "--vr")
            {
                mode = XrLaunchMode.Vr;
                continue;
            }

            if (normalized.StartsWith("--xr-mode=", StringComparison.Ordinal))
            {
                mode = ParseXrModeValue(normalized.Substring("--xr-mode=".Length));
                continue;
            }

            if (normalized == "--xr-mode" && i + 1 < args.Length)
            {
                mode = ParseXrModeValue(args[++i]);
            }
        }

        return mode;
    }

    private void LaunchDebugConsoleProcess()
    {
        try
        {
            if (IsDebugConsoleRunning())
            {
                LumoraLogger.Log("DebugConsole: already running, not launching a duplicate process");
                return;
            }

            var executablePath = OS.GetExecutablePath();
            if (string.IsNullOrWhiteSpace(executablePath))
            {
                LumoraLogger.Warn("DebugConsole: could not resolve executable path");
                return;
            }

            var args = new List<string>();
            if (OS.HasFeature("editor"))
            {
                args.Add("--path");
                args.Add(ProjectSettings.GlobalizePath("res://"));
            }

            args.Add("--");
            args.Add(DebugConsoleFlag);
            args.Add("-desktop");
            args.Add("--xr-mode");
            args.Add("off");

            var processId = OS.CreateProcess(executablePath, args.ToArray(), false);
            if (processId > 0)
            {
                LumoraLogger.Log($"DebugConsole: launched separate process (pid={processId})");
            }
            else
            {
                LumoraLogger.Warn($"DebugConsole: process launch failed (pid={processId})");
            }
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"DebugConsole: process launch exception: {ex.Message}");
        }
    }

    private bool TryAcquireDebugConsoleLock()
    {
        try
        {
            _debugConsoleInstanceMutex = new ThreadingMutex(true, DebugConsoleMutexName, out var createdNew);
            _ownsDebugConsoleLock = createdNew;

            if (!createdNew)
            {
                _debugConsoleInstanceMutex.Dispose();
                _debugConsoleInstanceMutex = null;
            }

            return createdNew;
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"DebugConsole: failed to create single-instance lock: {ex.Message}");
            return true;
        }
    }

    private static bool IsDebugConsoleRunning()
    {
        try
        {
            if (ThreadingMutex.TryOpenExisting(DebugConsoleMutexName, out var existingMutex))
            {
                existingMutex.Dispose();
                return true;
            }
        }
        catch
        {
            // best effort, if the check fails allow the launch
        }

        return false;
    }

    private void InitializeLoadingScreen()
    {
        if (VerboseInit)
        {
            LumoraLogger.Debug("InitializeLoadingScreen: Loading loading screen scene...");
        }

        var loadingScreenScene = GD.Load<PackedScene>(LumAssets.UI.LoadingScreen);
        if (loadingScreenScene != null)
        {
            if (VerboseInit)
            {
                LumoraLogger.Debug("InitializeLoadingScreen: Scene loaded, instantiating...");
            }

            _loadingScreen = loadingScreenScene.Instantiate<LoadingScreen>();
            AddChild(_loadingScreen);
            LumoraLogger.Debug("LoadingScreen: Initialized and displayed");
        }
        else
        {
            LumoraLogger.Warn("LoadingScreen: Failed to load scene - continuing without loading UI");
        }
    }

    private async void StartInitialization()
    {
        if (VerboseInit)
        {
            LumoraLogger.Debug("StartInitialization: Beginning async initialization...");
        }

        try
        {
            EnterPhase(InitializationPhase.EnvironmentSetup);
            await PhaseEnvironmentSetup();

            EnterPhase(InitializationPhase.XRDetection);
            await PhaseXRDetection();

            EnterPhase(InitializationPhase.HeadOutputCreation);
            await PhaseHeadOutputCreation();

            EnterPhase(InitializationPhase.EngineCoreInit);
            await PhaseEngineCoreInit();

            EnterPhase(InitializationPhase.SystemIntegration);
            await PhaseSystemIntegration();

            EnterPhase(InitializationPhase.UserspaceSetup);
            await PhaseUserspaceSetup();

            EnterPhase(InitializationPhase.Ready);
            OnEngineReady();
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"LumoraEngineRunner: Initialization failed at phase {_currentPhase}: {ex.Message}");
            LumoraLogger.Error($"Stack trace: {ex.StackTrace}");
            // a server that never came up exits, a supervisor sees the code instead of a process doing nothing - xlinka
            if (_serverMode)
            {
                GetTree().Quit(1);
                return;
            }
            _loadingScreen?.ShowError(LoadingScreen.PhaseMessages.Failed);
            DisplayServer.ScreenSetKeepOn(false);
        }
    }

    // a phase's work runs on main between frames, a stuck start names the phase it stuck in. the frame stages take over
    // again at the next frame - xlinka
    private void EnterPhase(InitializationPhase phase)
    {
        _currentPhase = phase;
        Lumora.Core.Logging.MainThreadWatch.SetStage($"startup phase {phase}");
    }

    private async Task PhaseEnvironmentSetup()
    {
        LumoraLogger.StartupCheckpoint("[Phase 1/6] Environment Setup");
        _loadingScreen?.UpdatePhase(0);

        // OpenXR owns the Android surface and a desktop vsync change can recreate it during startup - xlinka
        // on Linux the window keeps its vsync through loading. off here and back on when settings apply was two swap
        // chain rebuilds right at the end of loading, where Linux players froze in the overlay's present (issue 314).
        // a headset session turns it off itself when it starts - xlinka
        // a headless window can't wait on a display, uncapped it spins at 100 to 140 frames a second for nothing - xlinka
        global::Godot.Engine.MaxFps = _serverMode ? ServerBoot.TickRate() : 0;
        // physics steps with the world, one step a tick whatever the tick rate - xlinka
        if (_serverMode)
            global::Godot.Engine.PhysicsTicksPerSecond = ServerBoot.TickRate();
        if (!_serverMode && !AndroidDeviceMode.IsHeadset && OS.GetName() != "Linux")
            DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);

        if (!_serverMode)
            DisplayServer.ScreenSetKeepOn(true);

        var args = GetAllCommandLineArgs().ToArray();
        LumoraLogger.Log($"Command-line args: {string.Join(" ", args)}");
        LogLaunchDiagnostics();
        _xrLaunchMode = _serverMode ? XrLaunchMode.Desktop : ResolveXrLaunchMode();
        LumoraLogger.Log($"XR launch mode: {_xrLaunchMode}");
        Lumora.Godot.Hooks.TextureStreaming.Configure(!LaunchArgs.HasFlag("--no-texture-streaming"));

        await Task.Delay(150); // Artificial delay to show phase message
    }

    // thread pool floor goes up before burst imports, the pools bloody slow worker injection otherwise holds up
    // hundreds of asset loads and decodes. the floor only allows threads, it doesnt make them while idle - xlinka
    private static void WidenThreadPoolForAssetBursts()
    {
        try
        {
            System.Threading.ThreadPool.GetMinThreads(out int workers, out int completion);
            int wantWorkers = System.Math.Max(workers, System.Math.Max(32, System.Environment.ProcessorCount * 2));
            int wantCompletion = System.Math.Max(completion, 32);
            if (wantWorkers == workers && wantCompletion == completion)
                return;
            if (System.Threading.ThreadPool.SetMinThreads(wantWorkers, wantCompletion))
                LumoraLogger.Log($"Thread pool: minimum raised to {wantWorkers} workers / {wantCompletion} IO (was {workers}/{completion}).");
            else
                LumoraLogger.Warn($"Thread pool: refused a minimum of {wantWorkers}/{wantCompletion}; asset bursts will drain slowly.");
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"Thread pool: could not raise the minimum ({ex.Message}).");
        }
    }

    private void LogLaunchDiagnostics()
    {
        WidenThreadPoolForAssetBursts();
        LumoraLogger.Log($"Runtime: .NET {System.Environment.Version}, OS={RuntimeInformation.OSDescription}, Arch={RuntimeInformation.ProcessArchitecture}, CPUs={System.Environment.ProcessorCount}");
        LumoraLogger.Log($"Godot platform: {OS.GetName()}, model={SafeDiagnostic(OS.GetModelName)}");
        LumoraLogger.Log($"Host: {Lumora.Core.WinePlatform.Describe()}");

        // WHEN THE CODE THAT IS ACTUALLY RUNNING WAS BUILT. -xlinka
        LogAssemblyStamp("LumoraCore", typeof(Lumora.Core.Engine).Assembly);
        LogAssemblyStamp("LumoraHooks", typeof(Lumora.Godot.Hooks.SlotHook).Assembly);
        Lumora.Core.WinePlatform.LogOnce();
        LumoraLogger.Log($"Display: driver={DisplayServer.GetName()}, window={DisplayServer.WindowGetSize()}, screen={DisplayServer.ScreenGetSize()}");
        LinuxSessionReport.Log();
        // vendor, graphics api and card type too, a render bug that only one vendor sees cant be sorted from a bare card name
        // -xlinka
        LumoraLogger.Log($"Renderer: {SafeDiagnostic(RenderingServer.GetVideoAdapterName)} (vendor {SafeDiagnostic(RenderingServer.GetVideoAdapterVendor)}, "
            + $"{SafeDiagnostic(RenderingServer.GetCurrentRenderingDriverName)} {SafeDiagnostic(RenderingServer.GetVideoAdapterApiVersion)}, "
            + $"{SafeDiagnostic(() => RenderingServer.GetVideoAdapterType().ToString())})");
        // before the first settings read, so on those cards a multisampling mode starts with its occlusion and indirect
        // lighting rows off - xlinka
        Lumora.Core.EngineSettings.ScreenEffectsDriverFault = Lumora.Source.Godot.Rendering.ViewportQuality.ScreenEffectsDriverFault(
            SafeDiagnostic(RenderingServer.GetVideoAdapterName), SafeDiagnostic(RenderingServer.GetVideoAdapterVendor));
        if (Lumora.Core.EngineSettings.ScreenEffectsDriverFault)
            LumoraLogger.Log("Renderer: older AMD card on the Windows driver, its driver breaks occlusion and indirect lighting together with multisampling, so a mode that multisamples starts with them off; Settings > Graphics turns them back on");
    }

    private static void LogAssemblyStamp(string name, Assembly assembly)
    {
        try
        {
            // Assembly.Location is EMPTY for anything loaded from a bundle or byte array, which is how godot loads these of
            // course, so look for the file beside the app
            var path = assembly.Location;
            if (string.IsNullOrEmpty(path))
            {
                var guess = System.IO.Path.Combine(AppContext.BaseDirectory, assembly.GetName().Name + ".dll");
                if (System.IO.File.Exists(guess))
                    path = guess;
            }
            string stamp = string.IsNullOrEmpty(path) || !System.IO.File.Exists(path)
                ? "unknown"
                : System.IO.File.GetLastWriteTime(path).ToString("HH:mm:ss");
            LumoraLogger.Log($"Build: {name} written {stamp}");
        }
        catch (Exception ex)
        {
            LumoraLogger.Log($"Build: {name} stamp unavailable ({ex.Message})");
        }
    }

    private static string SafeDiagnostic(Func<string> read)
    {
        try
        {
            var value = read();
            return string.IsNullOrWhiteSpace(value) ? "unknown" : value;
        }
        catch
        {
            return "unknown";
        }
    }

    private async Task PhaseXRDetection()
    {
        LumoraLogger.StartupCheckpoint("[Phase 2/6] XR Detection");
        _loadingScreen?.UpdatePhase(1);
        if (_serverMode)
        {
            LumoraLogger.Log("XR Device: off (server)");
            GetViewport().UseXR = false;
            return;
        }
        _ = Task.Run(OpenXRActionMapCheck.Run);

        if (_xrLaunchMode == XrLaunchMode.Desktop)
        {
            LumoraLogger.Log("XR Device: Disabled (desktop launch mode)");
            GetViewport().UseXR = false;
            await Task.Delay(120);
            return;
        }

        var xrInterface = XRServer.FindInterface("OpenXR");
        if (xrInterface == null)
        {
            if (OS.HasFeature("android"))
            {
                LumoraLogger.Error("XR: OpenXR interface not found on standalone Android. " +
                    "The OpenXR Vendors plugin / loader for this headset is probably missing from the APK. Quitting.");
                GetTree().Quit();
                return;
            }

            if (_xrLaunchMode == XrLaunchMode.Vr)
                LumoraLogger.Warn("XR: VR mode requested, but OpenXR interface was not found. Running in screen mode.");
            else
                LumoraLogger.Log("XR Device: None (Screen Mode)");

            GetViewport().UseXR = false;
            await Task.Delay(120);
            return;
        }

        var openXRInterface = xrInterface as OpenXRInterface;
        ViewportQuality.ConfigureOpenXRBeforeInitialize(openXRInterface, LumoraLogger.Log);

        if (!xrInterface.IsInitialized())
        {
            LumoraLogger.StartupCheckpoint("XR: OpenXR interface found but not initialized. Attempting Initialize()...");
            bool steered = OpenXRRuntimeReport.SteerToRunningSteamVR();
            if (steered)
                LumoraLogger.Log($"XR: SteamVR is running, so VR goes through it rather than {OpenXRRuntimeReport.Describe(OpenXRRuntimeReport.ActivePath)}: SteamVR and its overlays stay up");
            bool started = xrInterface.Initialize();
            if (!started && steered && OpenXRRuntimeReport.Unsteer())
            {
                LumoraLogger.StartupCheckpoint($"XR: SteamVR has no headset; asking {OpenXRRuntimeReport.Describe(OpenXRRuntimeReport.ActivePath)} instead");
                started = xrInterface.Initialize();
            }
            else if (!started && OpenXRRuntimeReport.SteerToRunningSteamVR())
            {
                LumoraLogger.StartupCheckpoint($"XR: {OpenXRRuntimeReport.Describe(OpenXRRuntimeReport.ActivePath)} has no headset but SteamVR is running (Steam Link streams through it); asking SteamVR instead");
                started = xrInterface.Initialize();
            }
            if (!started)
            {
                if (OS.HasFeature("android"))
                {
                    LumoraLogger.Error("XR: OpenXR Initialize() failed on standalone Android. " +
                        "Check the device's OpenXR runtime is installed and the APK has the correct loader. Quitting.");
                    GetTree().Quit();
                    return;
                }

                var diagnosis = OpenXRRuntimeReport.DiagnoseNoHeadset();
                if (_xrLaunchMode == XrLaunchMode.Vr)
                    LumoraLogger.Warn($"XR: OpenXR Initialize() failed with VR mode requested - falling back to screen mode. {diagnosis}");
                else
                    LumoraLogger.Log($"XR: OpenXR runtime present but no headset session - screen mode. {diagnosis}");
                GetViewport().UseXR = false;
                await Task.Delay(120);
                return;
            }
        }

        LumoraLogger.StartupCheckpoint("XR: OpenXR interface initialized.");
        if (XRServer.PrimaryInterface == null)
            XRServer.PrimaryInterface = xrInterface;

        _openXRInterface = openXRInterface!;
        GetViewport().UseXR = false;
        var xrViewport = EnsureXRViewport();
        var xrCamera = GetNodeOrNull<XRCamera3D>("%XRCamera3D");
        if (xrCamera != null && xrCamera.GetViewport() == xrViewport)
        {
            xrCamera.MakeCurrent();
            // The root can draw before XRCamera's next internal tick fills its stereo projections. - xlinka
            var size = xrViewport.GetVisibleRect().Size;
            var projections = XRServer.GetCameraProjections(xrCamera.Tracker,
                size.X / Math.Max(size.Y, 1f), xrCamera.Near, xrCamera.Far);
            _xrApi ??= new OpenXRApiExtension();
            // The session can exist before the runtime has supplied its first head pose. - xlinka
            var offsets = _xrApi.IsRunning() && _xrApi.GetPredictedDisplayTime() > 0
                ? XRServer.GetCameraOffsets(xrCamera.Tracker)
                : new global::Godot.Collections.Array<Transform3D>();
            if (projections.Count > 0 && projections.Count == xrInterface.GetViewCount()
                && (offsets.Count == 0 || offsets.Count == projections.Count))
                RenderingServer.CameraSetXRProjections(xrCamera.GetCameraRid(), projections, offsets);
        }
        ConfigureOpenXRViewport(xrViewport);
        ConnectOpenXREvents(_openXRInterface);

        _vrInitializedAtBoot = true;

        LumoraLogger.Log(UseRootViewportForXr
            ? "XR Device: OpenXR (Active) - root viewport renders the HMD"
            : "XR Device: OpenXR (Active) - dedicated XR viewport renders HMD, root viewport stays desktop");
        TrimStandaloneRendering();
        AttachVrLoadingEnvironment();
        await Task.Delay(120);
    }

    private void TrimStandaloneRendering()
    {
        if (!HeadsetDeviceMode.IsHeadset)
            return;

        var root = GetViewport();
        bool rootIsEyeRender = _xrViewport == root;
        if (!rootIsEyeRender)
        {
            root.Disable3D = true;
            root.Msaa3D = Viewport.Msaa.Disabled;
            root.ScreenSpaceAA = Viewport.ScreenSpaceAAEnum.Disabled;
        }

        int glowOff = 0;
        foreach (var env in new[] { root.World3D?.Environment, _xrViewport?.World3D?.Environment, _xrViewport?.GetCamera3D()?.Environment })
        {
            if (env == null || !env.GlowEnabled)
                continue;
            env.GlowEnabled = false;
            glowOff++;
        }

        LumoraLogger.Log(rootIsEyeRender
            ? $"Standalone: root viewport IS the eye render; glow disabled on {glowOff} environment(s)"
            : $"Standalone: root viewport 3D disabled (headset viewport is the only 3D render); glow disabled on {glowOff} environment(s)");
    }

    private void AttachVrLoadingEnvironment()
    {
        if (_loadingScreen == null || !GodotObject.IsInstanceValid(_loadingScreen))
            return;

        if (_xrViewport == null || !GodotObject.IsInstanceValid(_xrViewport))
        {
            LumoraLogger.Warn("LoadingScreen: VR environment skipped - XR viewport missing after OpenXR init.");
            return;
        }

        var xrCamera = _xrViewport.GetCamera3D()
            ?? GetTree()?.CurrentScene?.GetNodeOrNull<Camera3D>("%XRCamera3D");
        if (xrCamera == null)
        {
            LumoraLogger.Warn("LoadingScreen: VR environment skipped - XR viewport has no current camera and %XRCamera3D was not found.");
            return;
        }

        _loadingScreen.AttachVrEnvironment(xrCamera, _xrViewport);
    }

    private Viewport EnsureXRViewport()
    {
        if (_xrViewport != null && GodotObject.IsInstanceValid(_xrViewport))
            return _xrViewport;
        _xrViewport = XRViewportLayout.Ensure(GetTree()?.CurrentScene ?? this, GetViewport());
        return _xrViewport;
    }
    private void ConfigureOpenXRViewport(Viewport viewport)
    {
        if (viewport == null)
            return;

        if (!AndroidDeviceMode.IsHeadset)
            DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        ViewportQuality.ConfigureOpenXRAfterInitialize(_openXRInterface, viewport, LumoraLogger.Log);
        XRViewportLayout.ApplySessionState(GetViewport(), viewport, true, true);
    }

    private void ConnectOpenXREvents(OpenXRInterface xrInterface)
    {
        if (xrInterface == null || _openXRSignalsConnected)
            return;

        xrInterface.SessionBegun += OnOpenXRSessionBegun;
        xrInterface.SessionVisible += OnOpenXRVisibleState;
        xrInterface.SessionFocussed += OnOpenXRFocusedState;
        xrInterface.SessionStopping += OnOpenXRStopping;
        xrInterface.SessionLossPending += OnOpenXRLossPending;
        xrInterface.InstanceExiting += OnOpenXRExiting;
        xrInterface.PoseRecentered += OnOpenXRPoseRecentered;
        _openXRSignalsConnected = true;

        // Android can begin its session before bootstrap reaches these subscriptions. - xlinka
        _xrApi ??= new OpenXRApiExtension();
        if (_xrApi.IsRunning())
            OnOpenXRSessionBegun();
    }

    private void DisconnectOpenXREvents()
    {
        if (_openXRInterface == null || !_openXRSignalsConnected)
            return;

        _openXRInterface.SessionBegun -= OnOpenXRSessionBegun;
        _openXRInterface.SessionVisible -= OnOpenXRVisibleState;
        _openXRInterface.SessionFocussed -= OnOpenXRFocusedState;
        _openXRInterface.SessionStopping -= OnOpenXRStopping;
        _openXRInterface.SessionLossPending -= OnOpenXRLossPending;
        _openXRInterface.InstanceExiting -= OnOpenXRExiting;
        _openXRInterface.PoseRecentered -= OnOpenXRPoseRecentered;
        _openXRSignalsConnected = false;
    }

    private void OnOpenXRSessionBegun()
    {
        _xrPacing.Reset();
        if (_openXRInterface == null)
            return;

        if (AndroidDeviceMode.IsHeadset)
        {
            _openXRInterface.SetCpuLevel(OpenXRInterface.PerfSettingsLevel.SustainedHigh);
            _openXRInterface.SetGpuLevel(OpenXRInterface.PerfSettingsLevel.SustainedHigh);
        }

        var currentRefreshRate = _openXRInterface.DisplayRefreshRate;
        LumoraLogger.Log(currentRefreshRate > 0.0f
            ? $"OpenXR: Refresh rate reported as {currentRefreshRate}"
            : "OpenXR: No refresh rate given by XR runtime");

        var newRate = currentRefreshRate;
        var availableRates = _openXRInterface.GetAvailableDisplayRefreshRates();
        if (availableRates.Count == 0)
        {
            LumoraLogger.Log("OpenXR: Target does not support refresh rate extension");
        }
        else if (availableRates.Count == 1)
        {
            newRate = (float)availableRates[0];
        }
        else
        {
            LumoraLogger.Log($"OpenXR: Available refresh rates: {availableRates}");
            // standalone headsets cap at 72. Pico 4 offers 90 but thats an 11.1 ms budget the 1.2x supersampled frame doesnt
            // fit and missing it halves us to 45
            // 72 Hz is 13.9 ms and fits with room, a steady 72 beats a 90 that keeps falling on its arse -xlinka
            float ceiling = HeadsetDeviceMode.IsHeadset ? StandaloneMaxRefreshRate : MaximumXrRefreshRate;
            newRate = 0f;
            foreach (float rate in availableRates)
            {
                if (rate > newRate && rate <= ceiling)
                    newRate = rate;
            }
            if (newRate <= 0f)
                newRate = currentRefreshRate;
        }

        if (newRate > 0.0f && Math.Abs(currentRefreshRate - newRate) > 0.01f)
        {
            LumoraLogger.Log($"OpenXR: Setting refresh rate to {newRate}");
            _openXRInterface.DisplayRefreshRate = newRate;
            currentRefreshRate = newRate;
        }

        if (currentRefreshRate > 0.0f)
        {
            var physicsRate = Math.Max(60, (int)Math.Round(currentRefreshRate));
            global::Godot.Engine.PhysicsTicksPerSecond = physicsRate;
            LumoraLogger.Log($"OpenXR: Physics tick rate set to {physicsRate}");
        }

        Lumora.Core.Engine.SetDisplayRefreshRate(CurrentDisplayRefreshRate());
    }

    private double CurrentDisplayRefreshRate()
    {
        bool xr = _xrViewport != null && GodotObject.IsInstanceValid(_xrViewport) && _xrViewport.UseXR;
        if (xr && _openXRInterface != null && GodotObject.IsInstanceValid(_openXRInterface))
        {
            float xrRate = _openXRInterface.DisplayRefreshRate;
            if (xrRate > 1f)
                return NoteDisplayRate(xrRate, "from the headset");
            double periodMs = XrDisplayPeriodMs();
            if (periodMs > 0.0)
                return NoteDisplayRate(1000.0 / periodMs, "from the headsets frame timing");
        }
        float screenRate = DisplayServer.ScreenGetRefreshRate(DisplayServer.WindowGetCurrentScreen());
        double rate = screenRate > 1f ? screenRate : 60.0;
        // a runtime without the refresh rate extension tells us nothing, the monitors rate stands in for the headset
        return NoteDisplayRate(rate, xr ? "the headset gives none, the monitors stands in" : "from the monitor");
    }

    private string? _displayRateSource;
    private long _displayRateHz;
    private OpenXRApiExtension? _xrApi;

    // the period the runtime gave this frames wait, the panels own refresh. a runtime without the refresh rate extension
    // still says it every frame. 0 when there is no running session
    private double XrDisplayPeriodMs() => XrDisplayPeriodMs(out _);

    private double XrDisplayPeriodMs(out long displayTimeNs)
    {
        displayTimeNs = 0;
        if (_openXRInterface == null || !GodotObject.IsInstanceValid(_openXRInterface) || !_openXRInterface.IsInitialized())
            return 0.0;
        _xrApi ??= new OpenXRApiExtension();
        if (!_xrApi.IsRunning())
            return 0.0;
        long shown = displayTimeNs = _xrApi.GetPredictedDisplayTime();
        long next = _xrApi.GetNextFrameTime();
        long periodNs = next - shown;
        // anything past half a second is a runtime that hasnt settled, nothing paces at 2 Hz
        return shown > 0 && periodNs > 0 && periodNs < 500_000_000 ? periodNs / 1_000_000.0 : 0.0;
    }

    // once per change, a player log couldnt tell the headsets rate from the monitors -xlinka
    private double NoteDisplayRate(double hz, string source)
    {
        long rounded = (long)System.Math.Round(hz);
        if (rounded != _displayRateHz || !ReferenceEquals(source, _displayRateSource))
        {
            _displayRateHz = rounded;
            _displayRateSource = source;
            LumoraLogger.Log($"Display rate: {rounded} Hz, {source}");
        }
        return hz;
    }

    private void OnOpenXRVisibleState()
    {
        if (!_xrIsFocused)
            return;

        _xrIsFocused = false;
        _xrPacing.Reset();
        _engine?.InputInterface?.ReportHeadsetFocus(false);
        LumoraLogger.Log("OpenXR: visible but not focused");
    }

    private void OnOpenXRFocusedState()
    {
        _xrPacing.Reset();
        _xrIsFocused = true;
        _engine?.InputInterface?.ReportHeadsetFocus(true);
        LumoraLogger.Log("OpenXR: focused");
    }

    private void OnOpenXRStopping()
    {
        _xrPacing.Reset();
        _engine?.InputInterface?.ReportHeadsetFocus(false);
        LumoraLogger.Log("OpenXR: stopping");
        RuntimeLeaving("it stopped the session");
    }

    private void OnOpenXRLossPending()
    {
        LumoraLogger.Log("OpenXR: session loss pending");
        RuntimeLeaving("it is about to lose the session");
    }

    private void OnOpenXRExiting()
    {
        LumoraLogger.Log("OpenXR: the runtime is exiting");
        RuntimeLeaving("it is exiting");
    }

    // a PC runtime stops the session when it quits, crashes or hands the headset to another app, never to resume it.
    // SteamVR's client inside this process calls abort() on a game that keeps asking it for events a few seconds after
    // its server went, that was the 22:50 crash in issue 456, so the frame loop lets go of it here and the window goes on
    // in desktop mode with the world and its session. standalone headsets stop and resume across sleep, they keep it - xlinka
    private bool _runtimeLeaving;

    private void RuntimeLeaving(string why)
    {
        if (_runtimeLeaving || XRModeManager.IsStandalone)
            return;
        _runtimeLeaving = true;
        LumoraLogger.Warn($"OpenXR: the headset runtime ended the session ({why}); the game carries on in desktop mode, VR is back after a restart");
        // the signal comes from inside the runtime's event poll, the interface lets go once that poll is done - xlinka
        Callable.From(LetGoOfRuntime).CallDeferred();
    }

    private void LetGoOfRuntime()
    {
        _xrIsFocused = false;
        _xrPacing.Reset();
        try
        {
            // an uninitialized interface is skipped by the frame loop, no more event polls, frame waits or input syncs
            // go to the runtime. the session and instance are freed when the process exits - xlinka
            if (_openXRInterface != null && GodotObject.IsInstanceValid(_openXRInterface) && _openXRInterface.IsInitialized())
                _openXRInterface.Uninitialize();
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"OpenXR: letting go of the runtime threw: {ex.Message}");
        }
        if (_xrModeManager != null && GodotObject.IsInstanceValid(_xrModeManager))
            _xrModeManager.RuntimeLeft();
    }

    private void OnOpenXRPoseRecentered()
    {
        Lumora.Source.Godot.Input.Drivers.TrackerSpaceWatch.NoteRecenter();
    }

    private async Task PhaseHeadOutputCreation()
    {
        LumoraLogger.StartupCheckpoint("[Phase 3/6] HeadOutput Creation");
        _loadingScreen?.UpdatePhase(2);

        // DesktopCamera sits under the root viewport and drives the window
        // XRCamera3D gets moved under XRViewport in PhaseXRDetection and drives the headset
        _mainCamera = GetNodeOrNull<Camera3D>("%DesktopCamera");
        if (_mainCamera == null)
        {
            LumoraLogger.Error("HeadOutput: %DesktopCamera not found in Bootstrap.tscn - falling back to a runtime-created camera under the root viewport.");
            _mainCamera = new Camera3D { Name = "MainCameraFallback" };
            GetViewport().AddChild(_mainCamera);
        }

        // EYES_ONLY_LAYER deliberately not in this mask, it carries the headless body twin only these two cameras draw -xlinka
        uint hiddenAndOverlay = (uint)(Lumora.Godot.Helpers.RenderHelper.HIDDEN_LAYER
            | Lumora.Godot.Helpers.RenderHelper.OVERLAY_LAYER
            | Lumora.Godot.Helpers.RenderHelper.FREECAM_INDICATOR_LAYER
            | Lumora.Godot.Helpers.RenderHelper.LOCAL_HEAD_LAYER
            | Lumora.Godot.Helpers.RenderHelper.OWN_NAMEPLATE_LAYER);
        // the hiding groups past bit twenty only show to the eyes if the eye masks hold those bits
        _mainCamera.CullMask = Lumora.Godot.Helpers.RenderHelper.WithHidingBits(_mainCamera.CullMask & ~hiddenAndOverlay);
        var xrCamera = GetNodeOrNull<Camera3D>("%XRCamera3D");
        if (xrCamera != null)
            xrCamera.CullMask = Lumora.Godot.Helpers.RenderHelper.WithHidingBits(xrCamera.CullMask & ~hiddenAndOverlay);
        _xrEyeCamera = xrCamera;

        // nobody looks through a server, no view, no overlays - xlinka
        if (_serverMode)
            return;

        _headOutput = new HeadOutput();
        AddChild(_headOutput);
        _headOutput.Initialize(_mainCamera);

        LumoraLogger.Log($"HeadOutput initialized with camera: {_mainCamera.Name}");

        _dashOverlay = new Lumora.Source.Godot.UI.DashScreenOverlay { Name = "DashScreenOverlay" };
        AddChild(_dashOverlay);
        // chat box overlays the window the same way, bottom left
        _chatOverlay = new Lumora.Source.Godot.UI.ChatBoxOverlay { Name = "ChatBoxOverlay" };
        AddChild(_chatOverlay);
        // desktop notices in a screen corner, clear of the chat box
        _loadingOverlay = new Lumora.Source.Godot.UI.WorldLoadOverlay { Name = "WorldLoadOverlay", Chat = _chatOverlay };
        AddChild(_loadingOverlay);

        _noticeOverlay = new Lumora.Source.Godot.UI.NoticeOverlay { Name = "NoticeOverlay", Chat = _chatOverlay, Loading = _loadingOverlay };
        AddChild(_noticeOverlay);


        await Task.Delay(180); // Artificial delay to show phase message
    }

    private async Task PhaseEngineCoreInit()
    {
        LumoraLogger.StartupCheckpoint("[Phase 4/6] Engine Core Initialization");
        _loadingScreen?.UpdatePhase(3);

        try
        {
            if (VerboseInit)
            {
                LumoraLogger.Debug("PhaseEngineCoreInit: Creating SystemInfoHook...");
            }

            _systemInfoHook = new SystemInfoHook();
            AddChild(_systemInfoHook);
            if (VerboseInit)
            {
                LumoraLogger.Debug("PhaseEngineCoreInit: SystemInfoHook created");
            }

            if (VerboseInit)
            {
                LumoraLogger.Debug("PhaseEngineCoreInit: Creating Engine instance...");
            }

            // DPAPI on Windows, derived fallback on Linux/Android. set before anything touches the bloody vault
            // engine init loads the local home and asset DB
            Lumora.Core.Persistence.LocalEncryption.Sealer = new PlatformSecretSealer();

            // a server has no home of its own, it only hosts what its config names - xlinka
            _engine = new Lumora.Core.Engine
            {
                AutoHostLocalHome = this.AutoHostLocalHome && !_serverMode,
                AutoConnectLocalHome = this.AutoConnectLocalHome && !_serverMode
            };
            // in an EXPORT GlobalizePath("res://") returns empty, cheers godot, so use the exe folder
            // bytes still load from the .pck in the asset hooks, root only has to be a consistent prefix -xlinka
            var resourceRoot = ProjectSettings.GlobalizePath("res://");
            if (string.IsNullOrWhiteSpace(resourceRoot))
            {
                resourceRoot = System.IO.Path.GetDirectoryName(OS.GetExecutablePath()) ?? string.Empty;
            }
            // Android executable path is the apk with an empty directory so both fallbacks are blank and every res:// asset
            // fails, fucking great
            // root only has to be a stable prefix the hooks strip so a synthetic folder under user data works -xlinka
            if (string.IsNullOrWhiteSpace(resourceRoot))
            {
                resourceRoot = System.IO.Path.Combine(OS.GetUserDataDir(), "res");
                LumoraLogger.Log($"LumoraEngineRunner: no on-disk resource root on this platform; using '{resourceRoot}' as the res:// prefix");
            }
            _engine.ResourceRoot = resourceRoot;
            Lumora.Core.Localization.LocaleManager.Reload();
            _engine.QuitRequested += OnQuitRequested;
            if (VerboseInit)
            {
                LumoraLogger.Debug("PhaseEngineCoreInit: Engine instance created");
            }

            // hooks have to be registered before engine init so slots get hooks when theyre created
            if (VerboseInit)
            {
                LumoraLogger.Debug("PhaseEngineCoreInit: Registering hooks...");
            }

            RegisterHooks();
            if (VerboseInit)
            {
                LumoraLogger.Debug("PhaseEngineCoreInit: Hooks registered");
            }

            // desktop capture and input live in their own assembly, handed in before anything asks for a monitor
            if (!_serverMode)
                Lumora.Core.Desktop.DesktopPlatform.Use(Lumora.Core.Desktop.DesktopBackends.Pick);

            // the machine ids only the engine can read, taken here on the main thread before the engine starts reading the rest
            Lumora.Core.Security.DeviceTraits.Use(DeviceHostValues.Read());
#if GODOT_PC
            if (!_serverMode || ShouldUseSteam())
                SteamAccountTicket.Attach();
#endif

            // BEFORE InitializeAsync cos it auto-hosts the local home and that listener shits itself with no manager
            // registered
            // Steam is already initialized here, early in _Ready -xlinka
            RegisterNetworkManagers();

            LumoraLogger.Debug("LumoraEngineRunner: Calling Engine.InitializeAsync()...");
            await _engine.InitializeAsync();

            LumoraLogger.Log("LumoraEngineRunner: Engine initialized successfully");
            StartServiceModes();

            if (VerboseInit)
            {
                LumoraLogger.Debug("PhaseEngineCoreInit: Initializing WorldManager hook...");
            }

            var worldManagerHook = WorldManagerHook.Constructor();
            // Hook set BEFORE Initialize() so existing worlds can find it
            _engine.WorldManager.Hook = worldManagerHook;
            worldManagerHook.Initialize(_engine.WorldManager, GetTree().Root);
            LumoraLogger.Debug("LumoraEngineRunner: WorldManager hook initialized");

            await Task.Delay(200); // artificial delay to show phase message, longer for core init
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"LumoraEngineRunner: Engine initialization failed: {ex.Message}");
            LumoraLogger.Error($"Stack trace: {ex.StackTrace}");
            throw;
        }
    }

    private async Task PhaseSystemIntegration()
    {
        LumoraLogger.StartupCheckpoint("[Phase 5/6] System Integration");
        _loadingScreen?.UpdatePhase(4);

        // already initialized in Engine.InitializeAsync
        _inputInterface = _engine.InputInterface;

        // a service page isn't a stream URL and only the platform layer can run the process that resolves one, so core gets
        // a resolver handed in -xlinka
        if (!_serverMode)
            Lumora.Core.Media.MediaServices.VideoServiceResolver = new Lumora.Source.Godot.Services.VideoServiceResolver();

        Lumora.Core.Components.UI.HeightStep.NobodyToAsk = IsHeadless();

        var audioOutput = IsHeadless() ? null : new GodotAudioDeviceOutput();
        // a server mixes for nobody, no mixer thread and no video decoder warming up - xlinka
        if (!_serverMode)
            _engine.AudioSystem.Initialize(audioOutput);
#if GODOT_PC
        if (!_serverMode)
            Lumora.Godot.Hooks.Video.LibVlcRuntime.WarmUp();
#endif

        if (!IsHeadless())
        {
            var audioInput = new GodotAudioDeviceInput();
            _engine.AudioSystem.RegisterAudioInput(new Lumora.Core.Audio.AudioInput(audioInput));

            if (OperatingSystem.IsWindows())
            {
                Lumora.Audio.Wasapi.WasapiEndpoints.Warn = message => Lumora.Core.Logging.Logger.Warn(message);
                foreach (var endpoint in Lumora.Audio.Wasapi.WasapiEndpoints.Enumerate())
                    _engine.AudioSystem.RegisterAudioInput(new Lumora.Core.Audio.AudioInput(endpoint));
            }
            else if (OperatingSystem.IsLinux() && !Lumora.Core.Engine.IsMobilePlatform)
            {
                Lumora.Audio.Pulse.PulseEndpoints.Warn = message => Lumora.Core.Logging.Logger.Warn(message);
                Lumora.Audio.Pulse.PulseEndpoints.Note = message => Lumora.Core.Logging.Logger.Log(message);
                foreach (var endpoint in Lumora.Audio.Pulse.PulseEndpoints.Enumerate())
                    _engine.AudioSystem.RegisterAudioInput(new Lumora.Core.Audio.AudioInput(endpoint));
            }

            // read settings first, the applier node isnt built till userspace phase which is two phases after the mixer opens
            // a device -xlinka
            _engine.AudioSystem.DevicePlatform = new GodotAudioDevicePlatform(audioInput, audioOutput);
            Lumora.Core.EngineSettings.Load();
            _engine.AudioSystem.ApplyDeviceSelection();
        }

        // builtin assets read from res:// through FileAccess
        Lumora.Nexus.Assets.BuiltinAssetHelper.PlatformLoader = (relativePath) =>
        {
            string resPath = $"res://{relativePath}";
            if (!FileAccess.FileExists(resPath))
            {
                LumoraLogger.Warn($"BuiltinAssetHelper: res:// path not found: '{resPath}'");
                return null!;
            }
            return FileAccess.GetFileAsBytes(resPath);
        };

        if (_serverMode)
        {
            RegisterServerServices();
            await Task.Delay(50);
            return;
        }

        RegisterInputDrivers();

        _xrModeManager = new XRModeManager();
        _xrModeManager.Name = "XRModeManager";
        AddChild(_xrModeManager);
        _xrModeManager.Initialize(
            _engine, _headOutput, _inputInterface, _mainCamera, _vrDriver,
            startingInVR: _vrInitializedAtBoot && !_runtimeLeaving,
            allowAutoVr: _xrLaunchMode != XrLaunchMode.Desktop);
        // a runtime that already ended the session during loading - xlinka
        if (_runtimeLeaving)
            _xrModeManager.RuntimeLeft();
        if (AndroidDeviceMode.IsPhone)
        {
            _xrModeManager.EnableTouchControls(_mouseDriver);
            OS.RequestPermission("android.permission.RECORD_AUDIO");
            // pictures, videos and music in shared storage, asked when the file browser first opens a folder there
            var storage = new AndroidStorageAccess { Name = "StorageAccess" };
            AddChild(storage);
            Lumora.Core.Files.StorageAccess.Current = storage;
        }

        Lumora.Core.Photos.PhotoEncoder.Platform = Lumora.Godot.Hooks.RenderTextureHook.Encode;
        Lumora.Core.Photos.PhotoLibrary.PicturesDirectory = OS.GetSystemDir(OS.SystemDir.Pictures);
        Lumora.Godot.Hooks.AvatarFallbackMaterial.WarmUp();
        Lumora.Godot.Helpers.RenderHelper.ViewerCamera = () =>
            _xrModeManager != null && GodotObject.IsInstanceValid(_xrModeManager)
                ? _xrModeManager.CurrentCamera
                : _mainCamera;

        await Task.Delay(150); // Artificial delay to show phase message
    }

    // a server reads no keyboard, mouse, pad, headset or tracker, has no clipboard, file dialog or view. it keeps the
    // local asset store, a saved world's local:// assets resolve through it - xlinka
    private void RegisterServerServices()
    {
        _localDB = new LocalDB();
        _ = _localDB.InitializeAsync();
        if (_engine != null)
            _engine.LocalDB = _localDB;
        LumoraLogger.Log("Input drivers: none (server)");
    }

    // XRModeManager creates the desktop scene overlay DesktopInput in desktop mode, VR mode has no extra scene node
    private void RegisterInputDrivers()
    {
        _keyboardDriver = new GodotKeyboardDriver();
        _inputInterface.RegisterKeyboardDriver(_keyboardDriver);

        _mouseDriver = new GodotMouseDriver();
        _inputInterface.RegisterMouseDriver(_mouseDriver);

        // registered as a plain input driver too so it gets the hot-plug hookup
        _gamepadDriver = new GodotGamepadDriver();
        _inputInterface.RegisterGamepadDriver(_gamepadDriver);
        _inputInterface.RegisterInputDriver(_gamepadDriver);
        _inputInterface.RegisterInputDriver(new GodotPeripheralDriver());

        _vrDriver = new GodotVRDriver();
        _vrDriver.InitializeVR();
        _vrDriver.FindXRNodes(GetTree().Root);
        _inputInterface.RegisterVRDriver(_vrDriver);
        _vrDriver.LogRuntimeDiagnostics();

        _picoMotionTrackerDriver = new PicoMotionTrackerDriver();
        _inputInterface.RegisterInputDriver(_picoMotionTrackerDriver);
        _vrDriver.AdditionalTrackerOf = _picoMotionTrackerDriver.TrackerOf;
        _slimeVrDriver = new SlimeVrDriver();
        _inputInterface.RegisterInputDriver(_slimeVrDriver);
        _inputInterface.RegisterInputDriver(new BatteryDriver());
        _inputInterface.AddFaceSource(OpenXREyeGaze.Source);

        // registered after the VR driver so its UpdateOrder runs after the OpenXR gaze floor it replaces -xlinka
        if (OperatingSystem.IsWindows())
            LumoraLogger.StartupCheckpoint("XR: Checking SRanipal support.");
        if (SRanipalDriver.ShouldRegister())
        {
            _sranipalDriver = new SRanipalDriver();
            _inputInterface.RegisterInputDriver(_sranipalDriver);
        }
        if (SteamLinkFaceDriver.ShouldRegister())
            _inputInterface.RegisterInputDriver(new SteamLinkFaceDriver());
        if (VirtualDesktopFaceDriver.ShouldRegister())
            _inputInterface.RegisterInputDriver(new VirtualDesktopFaceDriver());
        if (BabbleFaceDriver.ShouldRegister())
            _inputInterface.RegisterInputDriver(new BabbleFaceDriver());
        if (VrcFaceTrackingDriver.ShouldRegister())
        {
            _vrcFaceTrackingDriver = new VrcFaceTrackingDriver();
            _inputInterface.RegisterInputDriver(_vrcFaceTrackingDriver);
        }
        if (OperatingSystem.IsWindows() && !WinePlatform.IsWine)
        {
            _pimaxEyeDriver = new PimaxEyeDriver();
            _inputInterface.RegisterInputDriver(_pimaxEyeDriver);
        }
        if (FaceTrackerDetect.ShouldRegister())
            _inputInterface.RegisterInputDriver(new FaceTrackerDetect());
        if (ChatOscBridge.ShouldRegister())
            _inputInterface.RegisterInputDriver(new ChatOscBridge());
        LumoraLogger.Log($"Input drivers: keyboard={_keyboardDriver.GetType().Name}, mouse={_mouseDriver.GetType().Name}, gamepad={_gamepadDriver.ConnectedPadCount} pad(s), vr={_vrDriver.VRSystemName}, active={_vrDriver.IsVRActive}");

        _localDB = new LocalDB();
        _ = _localDB.InitializeAsync();

        // wires LocalDB into Engine for local:// URI resolution
        if (_engine != null)
        {
            _engine.LocalDB = _localDB;
        }

        // clipboard TEXT for text fields. ClipboardImporter below is the FILE/IMAGE side and feeds the asset pipeline
        _inputInterface.ClipboardText = new GodotClipboardText();
#if GODOT_PC
        // writes pictures to the clipboard cos godots clipboard can read an image but cant set one, ffs
        if (OperatingSystem.IsWindows())
            _inputInterface.ClipboardImage = new Lumora.Source.Godot.Input.WindowsClipboardPicture(new IntPtr(DisplayServer.WindowGetNativeHandle(DisplayServer.HandleType.WindowHandle)));
        else if (OperatingSystem.IsLinux())
            _inputInterface.ClipboardImage = new Lumora.Source.Godot.Input.LinuxClipboardPicture();
#endif
        if (GodotFileDialogs.Available)
            _inputInterface.FileDialogs = new MainThreadFileDialogs(new GodotFileDialogs());

        // colour at a world point in the view, for the eyedropper
        _inputInterface.ViewColorSampler = new GodotViewColorSampler(() => GetViewport()?.GetCamera3D() ?? _mainCamera);

        // world only render for session and saved world thumbnails, works with the dash open too
        _inputInterface.ViewCapture = new GodotViewCapture(this,
            () => Lumora.Godot.Helpers.RenderHelper.ViewerCamera?.Invoke() ?? _mainCamera);

        // a confirmed link opens in this machines browser, an intent on a phone
        _inputInterface.Browser = new GodotBrowserOpener();

        _clipboardImporter = new ClipboardImporter();
        _clipboardImporter.Name = "ClipboardImporter";
        AddChild(_clipboardImporter);
        _clipboardImporter.Initialize(_localDB, _mainCamera);
        _clipboardImporter.OnAssetImported += OnClipboardAssetImported;
        LumoraLogger.Debug("ClipboardImporter: Created for paste handling");
    }

    // try/catch cos the headless display server has no clipboard and throws instead of just returning empty, ffs -xlinka
    // Win32 hands the clipboard round through the window, the world thread asks main
    private sealed class GodotClipboardText : IClipboardText
    {
        public string GetText() => WorldStepper.RunOnMain(ReadText);

        public void SetText(string text) => WorldStepper.RunOnMain(() => WriteText(text));

        private static string ReadText()
        {
            try
            {
                return DisplayServer.ClipboardGet() ?? string.Empty;
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"Clipboard: read failed: {ex.Message}");
                return string.Empty;
            }
        }

        private static void WriteText(string text)
        {
            try
            {
                DisplayServer.ClipboardSet(text ?? string.Empty);
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"Clipboard: write failed: {ex.Message}");
            }
        }
    }

    // ShellOpen off the main thread is asking for it, so it waits for the next idle frame there
    private sealed class GodotBrowserOpener : IBrowserOpener
    {
        public bool Open(Uri address)
        {
            if (address == null || !address.IsAbsoluteUri || (address.Scheme != Uri.UriSchemeHttp && address.Scheme != Uri.UriSchemeHttps))
                return false;
            string text = address.AbsoluteUri;
            string host = address.IdnHost;
            Callable.From(() =>
            {
                var error = OS.ShellOpen(text);
                if (error != Error.Ok)
                    LumoraLogger.Warn($"Browser: couldn't open {host}: {error}");
            }).CallDeferred();
            return true;
        }
    }

    private sealed class GodotViewColorSampler : IViewColorSampler
    {
        private readonly Func<Camera3D?> _resolveCamera;

        public GodotViewColorSampler(Func<Camera3D?> resolveCamera)
        {
            _resolveCamera = resolveCamera;
        }

        // a GPU readback, the world thread asks main
        public bool TrySample(float3 worldPoint, out colorHDR color)
        {
            var sampled = colorHDR.White;
            bool found = WorldStepper.RunOnMain(() => Sample(worldPoint, out sampled));
            color = sampled;
            return found;
        }

        private bool Sample(float3 worldPoint, out colorHDR color)
        {
            color = colorHDR.White;
            try
            {
                var camera = _resolveCamera();
                if (camera == null || !GodotObject.IsInstanceValid(camera) || !camera.IsInsideTree())
                {
                    return false;
                }

                var point = new Vector3(worldPoint.x, worldPoint.y, worldPoint.z);
                if (camera.IsPositionBehind(point))
                {
                    return false;
                }

                var viewport = camera.GetViewport();
                // in VR the window shows the headset eye and renders no world of its own, see XRModeManager, so its pixels arent
                // the view
                // an armed eyedropper turns that render back on
                if (viewport == null || viewport.Disable3D)
                {
                    return false;
                }

                var image = viewport.GetTexture()?.GetImage();
                if (image == null || image.IsEmpty())
                {
                    return false;
                }

                // UnprojectPosition returns visible-rect coords not backbuffer pixels, render scaling and content scale, cheers
                // for that
                // normalize through the rect or a scaled viewport samples the wrong pixel
                var rect = viewport.GetVisibleRect();
                if (rect.Size.X <= 0f || rect.Size.Y <= 0f)
                {
                    return false;
                }
                var screen = camera.UnprojectPosition(point);
                float u = screen.X / rect.Size.X;
                float v = screen.Y / rect.Size.Y;
                if (u < 0f || u >= 1f || v < 0f || v >= 1f)
                {
                    return false;
                }

                int x = System.Math.Clamp((int)(u * image.GetWidth()), 0, image.GetWidth() - 1);
                int y = System.Math.Clamp((int)(v * image.GetHeight()), 0, image.GetHeight() - 1);

                // laser reticle, a ~10px additive quad, contaminates the centre pixel so average four pixels on a ring outside it
                const int ring = 14;
                float r = 0f, g = 0f, b = 0f;
                int samples = 0;
                ReadOnlySpan<(int dx, int dy)> offsets = stackalloc (int, int)[] { (ring, ring), (-ring, ring), (ring, -ring), (-ring, -ring) };
                foreach (var (dx, dy) in offsets)
                {
                    int sx = x + dx, sy = y + dy;
                    if (sx < 0 || sy < 0 || sx >= image.GetWidth() || sy >= image.GetHeight())
                        continue;
                    var p = image.GetPixelv(new Vector2I(sx, sy));
                    r += p.R; g += p.G; b += p.B;
                    samples++;
                }
                if (samples == 0)
                {
                    var centre = image.GetPixelv(new Vector2I(x, y));
                    color = new colorHDR(centre.R, centre.G, centre.B, 1f);
                    return true;
                }
                color = new colorHDR(r / samples, g / samples, b / samples, 1f);
                return true;
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"ViewColorSampler: read failed: {ex.Message}");
                return false;
            }
        }
    }

    private sealed class GodotViewCapture : IViewCapture
    {
        private readonly Node _host;
        private readonly Func<Camera3D?> _resolveCamera;
        private Task<byte[]?>? _pending;
        private Lumora.Core.World? _captureWorld;
        private int _width;
        private int _height;

        public GodotViewCapture(Node host, Func<Camera3D?> resolveCamera)
        {
            _host = host;
            _resolveCamera = resolveCamera;
        }

        public bool TryCapture(int width, int height, out byte[] jpeg)
        {
            jpeg = Array.Empty<byte>();
            // the world is read here on the caller, a world frame waiting on this call can hold the very lock main would want - xlinka
            var world = Lumora.Core.Engine.Current?.WorldManager?.FocusedWorld;
            if (world == null || world.IsDestroyed || world.IsLoading || width <= 0 || height <= 0)
                return false;
            var captured = Array.Empty<byte>();
            try
            {
                bool ok = WorldStepper.RunOnMain(() => CollectOrStart(world, width, height, out captured));
                jpeg = captured;
                return ok;
            }
            catch (TimeoutException ex)
            {
                LumoraLogger.Warn($"ViewCapture: {ex.Message}, no picture this time");
                return false;
            }
        }

        // main thread, godot work only - xlinka
        private bool CollectOrStart(Lumora.Core.World world, int width, int height, out byte[] jpeg)
        {
            jpeg = Array.Empty<byte>();
            if (_pending != null)
            {
                if (!_pending.IsCompleted)
                    return false;
                var result = _pending.GetAwaiter().GetResult();
                _pending = null;
                if (ReferenceEquals(world, _captureWorld) && width == _width && height == _height
                    && result is { Length: > 0 })
                {
                    jpeg = result;
                    return true;
                }
            }
            _captureWorld = world;
            _width = width;
            _height = height;
            _pending = CaptureAsync(world, width, height);
            return false;
        }

        private async Task<byte[]?> CaptureAsync(Lumora.Core.World world, int width, int height)
        {
            SubViewport? viewport = null;
            try
            {
                var source = _resolveCamera();
                if (source == null || !GodotObject.IsInstanceValid(source) || !source.IsInsideTree()
                    || !GodotObject.IsInstanceValid(_host) || !_host.IsInsideTree())
                    return null;
                var tree = _host.GetTree();
                viewport = new SubViewport
                {
                    Name = "WorldThumbnail",
                    Size = new Vector2I(width, height),
                    World3D = source.GetWorld3D(),
                    GuiDisableInput = true,
                    RenderTargetUpdateMode = SubViewport.UpdateMode.Always,
                    RenderTargetClearMode = SubViewport.ClearMode.Always,
                    Msaa3D = Viewport.Msaa.Msaa2X,
                };
                var camera = new Camera3D
                {
                    Transform = source.GlobalTransform,
                    Projection = source.Projection,
                    Fov = source.Fov,
                    Size = source.Size,
                    KeepAspect = source.KeepAspect,
                    Near = source.Near,
                    Far = source.Far,
                    Environment = source.Environment,
                    Attributes = source.Attributes,
                    CullMask = source.CullMask & ~(uint)(Lumora.Godot.Helpers.RenderHelper.PRIVATE_LAYER
                        | Lumora.Godot.Helpers.RenderHelper.TEMP_LAYER | Lumora.Godot.Helpers.RenderHelper.HIDDEN_LAYER
                        | Lumora.Godot.Helpers.RenderHelper.OVERLAY_LAYER | Lumora.Godot.Helpers.RenderHelper.FREECAM_INDICATOR_LAYER),
                    Current = true,
                };
                viewport.AddChild(camera);
                _host.AddChild(viewport);

                // waits for this viewport to draw, not an earlier composited window frame
                await _host.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                await _host.ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                if (world.IsDestroyed || !ReferenceEquals(world, Lumora.Core.Engine.Current?.WorldManager?.FocusedWorld)
                    || !GodotObject.IsInstanceValid(viewport))
                    return null;

                using var image = viewport.GetTexture()?.GetImage();
                if (image == null || image.IsEmpty())
                    return null;

                // Forward+ can hand back HDR data and JPEG needs 8 bit
                if (image.GetFormat() != Image.Format.Rgb8)
                    image.Convert(Image.Format.Rgb8);

                var data = image.SaveJpgToBuffer(JpegQuality);
                return data is { Length: > 0 } ? data : null;
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"ViewCapture: read failed: {ex.Message}");
                return null;
            }
            finally
            {
                if (viewport != null && GodotObject.IsInstanceValid(viewport))
                    viewport.QueueFree();
            }
        }

        // thumbnails ride inside session announcements, bytes matter more than the last few percent of quality at 256x144
        private const float JpegQuality = 0.75f;
    }

    private void OnClipboardAssetImported(string filePath, Lumora.Core.Slot slot)
    {
        LumoraLogger.Debug($"ClipboardImporter: Asset imported from '{filePath}' to slot '{slot?.SlotName.Value}'");
    }


    private async Task PhaseUserspaceSetup()
    {
        LumoraLogger.StartupCheckpoint("[Phase 6/6] Userspace Setup");
        _loadingScreen?.UpdatePhase(5);

        if (_serverMode)
        {
            Userspace.SetupMinimal(_engine);
            await Task.Delay(50);
            return;
        }

        try
        {
            var userspace = Userspace.SetupUserspace(_engine);
            LumoraLogger.Log($"LumoraEngineRunner: Userspace created: '{userspace.WorldName.Value}'");

            var dashboardToggle = new DashboardToggle();
            dashboardToggle.Name = "DashboardToggle";
            AddChild(dashboardToggle);
            _dashboardToggle = dashboardToggle;
            LumoraLogger.Debug("LumoraEngineRunner: DashboardToggle created");

        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"LumoraEngineRunner: Failed to setup userspace: {ex.Message}");
            throw;
        }

        await Task.Delay(100); // Allow world to initialize
        LumoraLogger.Debug("LumoraEngineRunner: Userspace setup complete");
    }

    private async void OnEngineReady()
    {
        LumoraLogger.Log("LumoraEngineRunner: Engine initialization COMPLETE!");

        _loadingScreen?.UpdatePhase(6);

        // a service with no display has no view to keep smooth, its world stays on main
        if (!IsHeadless())
        {
            _stepper = WorldThreadGlue.Create();
            if (_stepper != null)
                _viewClock.Attach(GetTree());
            // the stepper is kept but CanThreadWorld keeps every frame on main, say what actually runs - xlinka
            LumoraLogger.Log(_stepper != null
                ? "LumoraEngineRunner: one world frame per drawn frame on the main thread, the draw runs on its own thread when that is on"
                : "LumoraEngineRunner: this engine can't lend its main thread, every world frame stays on main");
        }

        _engineInitialized = true;

        // no view to picture, no presence, no inspector, the server takes over the frame from here - xlinka
        if (_serverMode)
        {
            Lumora.Core.Engine.PlatformWorkPendingProvider = static () => MainThreadWork.Pending;
            Lumora.Core.Engine.RendererQueueFlush = static () => RendererQueueProbe.Flush("a world's hooks");
            Lumora.Core.Engine.SetDisplayRefreshRate(ServerBoot.TickRate());
            ServerBoot.Begin(_engine);
            return;
        }

        _sessionThumbnails = new Lumora.Source.Godot.Services.SessionThumbnailService { Name = "SessionThumbnails" };
        AddChild(_sessionThumbnails);

        // discord rich presence, fails soft with no app ID or no Discord running. _Process refreshes it
        // invites stay pending through startup and other world loads. a repeat invite to an open world focuses it, no
        // second connection to the same session
        DiscordManager.JoinRequested = uri =>
        {
            if (_engine?.WorldManager == null || _engine.WorldLoadingService?.IsLoading == true)
                return false;
            foreach (var world in _engine.WorldManager.Worlds)
            {
                if (!world.IsDisposed && world.SessionURLs.Contains(uri))
                {
                    _engine.WorldManager.FocusWorld(world);
                    return true;
                }
            }
            var addresses = DiscordJoinLink.Addresses(uri, LookUpSession);
            if (addresses == null)
                return false;
            if (_engine.WorldLoadingService is { } loader)
            {
                if (loader.JoinSessionAsync(DiscordPresence.InviteName.Resolve(), addresses, focusWhenReady: true) == null)
                    LumoraLogger.Warn($"Discord invite: join of {uri} not started, another join is still in progress");
            }
            else
                _engine.JoinThroughLoader(DiscordPresence.InviteName.Resolve(), uri);
            return true;
        };
        DiscordManager.Initialize();
        DiscordManager.UpdatePresence(_engine.WorldManager?.FocusedWorld);

        // read by the settle gate and the shared load allowance
        Lumora.Core.Engine.PlatformWorkPendingProvider = static () => MainThreadWork.Pending;
        // whichever thread runs the world frame holds the main role, the renderer runs its queue for it right there
        Lumora.Core.Engine.RendererQueueFlush = static () => RendererQueueProbe.Flush("a world's hooks");
        Lumora.Core.Engine.SetDisplayRefreshRate(CurrentDisplayRefreshRate());

        if (_clipboardImporter != null)
        {
            _clipboardImporter.SetEngine(_engine);
            LumoraLogger.Debug("ClipboardImporter: Configured with engine reference");
        }
        // imports and the paste read the platform, a world frame on the world thread hands them to main
        if (Lumora.Core.Components.Import.ImportHandlers.Image is { } image && image is not MainThreadImageImport)
            Lumora.Core.Components.Import.ImportHandlers.Image = new MainThreadImageImport(image);
        if (Lumora.Core.Components.Import.ImportHandlers.Model is { } model && model is not MainThreadModelImport)
            Lumora.Core.Components.Import.ImportHandlers.Model = new MainThreadModelImport(model);
        if (Lumora.Core.Components.Import.ImportHandlers.Video is { } video && video is not MainThreadVideoImport)
            Lumora.Core.Components.Import.ImportHandlers.Video = new MainThreadVideoImport(video);
        if (Lumora.Core.Components.Import.ImportHandlers.Clipboard is { } paste && paste is not MainThreadPaste)
            Lumora.Core.Components.Import.ImportHandlers.Clipboard = new MainThreadPaste(paste);

        // bound to the "I" key
        _inspectorInputHandler = new InspectorInputHandler();
        _inspectorInputHandler.Name = "InspectorInputHandler";
        _inspectorInputHandler.Engine = _engine;
        AddChild(_inspectorInputHandler);
        LumoraLogger.Debug("InspectorInputHandler: Created for object inspection");

        if (DumpSceneTreeOnReady)
        {
            await Task.Delay(500); // Wait for everything to settle
            PrintSceneTree();
        }

        DisplayServer.ScreenSetKeepOn(false);


        await Task.Delay(450); // let the last progress update show before fading into the world

        if (_loadingScreen != null && GodotObject.IsInstanceValid(_loadingScreen))
        {
            LumoraLogger.Debug("LoadingScreen: Hiding loading screen");
            _loadingScreen.Dismiss();
            _loadingScreen = null!;
        }

        var bootstrapSun = GetNodeOrNull<DirectionalLight3D>("%DirectionalLight3D");
        if (bootstrapSun != null && bootstrapSun.Visible)
        {
            bootstrapSun.Visible = false;
            LumoraLogger.Log("LumoraEngineRunner: bootstrap DirectionalLight3D off, worlds light themselves");
        }
    }

    public override void _PhysicsProcess(double delta) => _stepPacer.OnTick();

    public override void _Process(double delta)
    {
        Lumora.Core.Logging.MainThreadWatch.Beat();
        Lumora.Core.Logging.MainThreadWatch.SetStage(MainThreadStages.AfterWorldUpdate);
        using var frameStage = Lumora.Core.Logging.MainThreadWatch.Enter("world frame setup");
        if (!_engineInitialized || _shutdownRequested)
            return;
        using (Lumora.Core.Logging.MainThreadWatch.Enter("renderer command queue flush"))
            Lumora.Godot.Debug.RenderQueueWatch.Tick();

        // wall time since the last frame began. godots delta caps at max_physics_steps_per_frame steps, 133 ms at defaults
        // a profiler that cant see past 133 ms hides every real stall, fucking useless -xlinka
        long frameStart = System.Diagnostics.Stopwatch.GetTimestamp();
        _wallFrameMs = _frameStartTs != 0 ? (frameStart - _frameStartTs) * 1000.0 / System.Diagnostics.Stopwatch.Frequency : delta * 1000.0;
        if (_frameStartTs != 0)
            _engine.Metrics.RecordViewFrame(_wallFrameMs / 1000.0);
        _frameStartTs = frameStart;
        if (Lumora.Godot.Hooks.GodotSideCost.Enabled)
            CloseFrameStages(frameStart);
        // a world frame still open on the world thread is half done, nothing below reads or pokes the engine till it ends
        // and Godot draws this frame from the last finished state, the XR camera tracking the head on its own -xlinka
        bool worldOpen = _stepper != null && _stepper.IsFrameOpen;
        // the frame that just ended is whole now, wall time and our parts and its render all from the same frame
        // sent from the tail it took the last frames wall time minus this frames parts so a script stall showed up a
        // frame later as godot time, absolute bollocks -xlinka
        if (!worldOpen)
            SendDebugFrame(delta);
        double advance = _stepPacer.BeginFrame(delta, _wallFrameMs / 1000.0);
        _advanceFrames++;
        // still last frames engine time here, the part of that wall the world had, and the wait before this frame
        double idleMs = _viewClock.TakeIdleMs();
        _xrPacing.Frame(_xrViewport != null && GodotObject.IsInstanceValid(_xrViewport) && _xrViewport.UseXR,
            _wallFrameMs, idleMs, Lumora.Core.Engine.DisplayFrameMs);
        // a headset shows each world step for whole refreshes, the world moves on by exactly the refreshes the last
        // frame took - xlinka
        if (HeadsetPacesView())
            advance = HeadsetAdvance(_wallFrameMs, advance);
        if (_xrPacing.TryReport(System.Environment.TickCount64, out var pacing))
            ReportXrPacing(pacing);
        _worldAdvance += advance;
        Lumora.Godot.Hooks.ViewLatch.On = _xrViewport != null && GodotObject.IsInstanceValid(_xrViewport) && _xrViewport.UseXR;
        // Interpolate completed world frames together when view-first, decoupled or threaded. A world frame completed within one display frame lands immediately. - xlinka
        Lumora.Godot.Hooks.ViewBlend.On = _decoupler.ViewFirst || _decoupler.Decoupled || _worldThreaded;
        // the uploads drained at the top of this frame, before the world's turn - xlinka
        _decoupler.DisplayFrame(_wallFrameMs, ViewPeriodMs(), _hostEngineMs, idleMs, Lumora.Godot.Hooks.MainThreadWork.LastDrainMs);
        Lumora.Godot.Debug.SlowViewWatch.Frame(_wallFrameMs, _hostEngineMs, idleMs, ViewPeriodMs(), Lumora.Godot.Hooks.GodotSideCost.Enabled ? _stageMs : null);
        if (_xrIsFocused)
            Lumora.Source.Godot.Input.Drivers.TrackerSpaceWatch.Update(delta);

        if (_inputInterface == null && !_missingInputInterfaceWarned)
        {
            _missingInputInterfaceWarned = true;
            LumoraLogger.Warn("LumoraEngineRunner: No InputInterface available in _Process");
        }

        double _hostMspt = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        double hostPreMs;
        bool worldFinished;
        if (worldOpen)
        {
            Lumora.Godot.Debug.VideoMemoryWatch.Tick(delta, GetTree()?.Root);
            Lumora.Godot.Hooks.TextureStreaming.Tick();
            hostPreMs = (System.Diagnostics.Stopwatch.GetTimestamp() - frameStart) * _hostMspt;
            _hostNetworkMs = 0.0;
            long _engineTs = System.Diagnostics.Stopwatch.GetTimestamp();
            // a probe frame lends the world nothing, its length is what the view holds alone, see FrameDecoupler
            worldFinished = !_decoupler.Probing && ContinueWorldFrame();
            _hostEngineMs = (System.Diagnostics.Stopwatch.GetTimestamp() - _engineTs) * _hostMspt;
        }
        else
        {
            // one screen lens a display frame and the cursor ray cast through it, both before the world reads either,
            // see HeadOutput.SettleLens - xlinka
            _headOutput?.SettleLens();
            DesktopView()?.PublishView();
            hostPreMs = StartWorldFrame(delta, frameStart, out worldFinished);
        }
        KeepEyesOffFilmedAlone();

        long _tailTs = System.Diagnostics.Stopwatch.GetTimestamp();
        if (worldFinished)
            LandWorldFrame(delta, true);
        // spend the remaining world budget on the next frame instead of halving its rate after an overrun - xlinka
        // at most one new start per display frame, with fresh input and within the view budget - xlinka
        long _chainedTicks = 0;
        if (worldOpen && worldFinished && ChainLandsSooner())
        {
            _chainedFrames++;
            long _chainTs = System.Diagnostics.Stopwatch.GetTimestamp();
            double engineBefore = _hostEngineMs, networkBefore = _hostNetworkMs;
            StartWorldFrame(delta, _chainTs, out bool chainedFinished, _sliceEnds);
            if (chainedFinished)
                LandWorldFrame(delta, false);
            _chainedTicks = System.Diagnostics.Stopwatch.GetTimestamp() - _chainTs;
            // all of it ran inside the worlds share, it counts as the worlds, or the view takes it for its own part and
            // the next shares shrink for nothing -xlinka
            _hostEngineMs = engineBefore + _chainedTicks * _hostMspt;
            _hostNetworkMs += networkBefore;
        }
        if (!_serverMode)
        {
            Lumora.Source.Godot.Rendering.CameraSanity.Check(GetViewport(), _xrViewport);
            Lumora.Source.Godot.Rendering.PipelineMsaa.Follow(_xrViewport != null && GodotObject.IsInstanceValid(_xrViewport) && _xrViewport.UseXR ? _xrViewport : GetViewport());
        }
        // includes the telemetry send so the profiler counts its own cost, plus the platform polls before the network pump
        _hostTailMs = hostPreMs + (System.Diagnostics.Stopwatch.GetTimestamp() - _tailTs - _chainedTicks) * _hostMspt;

        if (Lumora.Godot.Hooks.GodotSideCost.Enabled)
        {
            _tsRunnerEnd = System.Diagnostics.Stopwatch.GetTimestamp();
            _runnerMs = (_tsRunnerEnd - frameStart) * _hostMspt;
            _stagePauseTicks = System.GC.GetTotalPauseDuration().Ticks;
            Lumora.Godot.Hooks.GodotSideCost.EnterStage(Lumora.Godot.Hooks.GodotSideCost.Stage.After);
        }
    }

    // the platform pumps, the network and a new world frame. deadline 0 = a slice of its own. returns the pumps time
    private double StartWorldFrame(double delta, long frameStart, out bool worldFinished, long deadline = 0)
    {
        double _hostMspt = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        long began = System.Diagnostics.Stopwatch.GetTimestamp();
        using var frameStage = Lumora.Core.Logging.MainThreadWatch.Enter("platform callbacks");
        _stepper?.DrainPosted();
#if GODOT_PC
        if (ShouldUseSteam())
        {
            using var steamStage = Lumora.Core.Logging.MainThreadWatch.Enter("Steam callbacks");
            SteamManager.RunCallbacks();
        }
#endif

        // typed commands, timers and restarts land here, before the network pump, so this frame's world update runs
        // what they queued - xlinka
        if (_serverMode)
        {
            Lumora.Core.Logging.MainThreadWatch.SetStage("server commands and timers");
            ServerBoot.Frame(_hostEngineMs);
            long serverTs = System.Diagnostics.Stopwatch.GetTimestamp();
            Lumora.Core.Logging.MainThreadWatch.SetStage("network callbacks");
            NetworkManagerRegistry.UpdateAll();
            _hostNetworkMs = (System.Diagnostics.Stopwatch.GetTimestamp() - serverTs) * _hostMspt;
            long serverEngineTs = System.Diagnostics.Stopwatch.GetTimestamp();
            Lumora.Core.Logging.MainThreadWatch.SetStage("world update");
            worldFinished = RunWorldFrame(deadline);
            _hostEngineMs = (System.Diagnostics.Stopwatch.GetTimestamp() - serverEngineTs) * _hostMspt;
            return (serverTs - frameStart) * _hostMspt;
        }

        // invite callbacks pump every frame, changed session details publish once a second
        long _discordTs = System.Diagnostics.Stopwatch.GetTimestamp();
        Lumora.Core.Logging.MainThreadWatch.SetStage("Discord callbacks");
        DiscordManager.Poll();
        _hostDiscordMs = (System.Diagnostics.Stopwatch.GetTimestamp() - _discordTs) * (1000.0 / System.Diagnostics.Stopwatch.Frequency);
        _discordPresenceTimer += delta;
        if (_discordPresenceTimer >= 1.0)
        {
            _discordPresenceTimer = 0.0;
            DiscordManager.UpdatePresence(_engine?.WorldManager?.FocusedWorld);
        }

        // headset can come and go and the window can change monitors, so the load allowance follows the refresh rate
        Lumora.Core.Logging.MainThreadWatch.SetStage("display refresh and texture streaming");
        _refreshRatePollTimer += delta;
        if (_refreshRatePollTimer >= 1.0)
        {
            _refreshRatePollTimer = 0.0;
            Lumora.Core.Engine.SetDisplayRefreshRate(CurrentDisplayRefreshRate());
        }

        // once a display frame, a frame started in the rest of a share already had them this display frame
        if (deadline == 0)
        {
            Lumora.Godot.Debug.VideoMemoryWatch.Tick(delta, GetTree()?.Root);
            Lumora.Godot.Hooks.TextureStreaming.Tick();
        }

        // pump after SteamManager.RunCallbacks() cos status-changed callbacks fire there, so transitions show the same frame -xlinka
        long _hostTs = System.Diagnostics.Stopwatch.GetTimestamp();
        double hostPreMs = (_hostTs - frameStart) * _hostMspt;

        Lumora.Core.Logging.MainThreadWatch.SetStage("network callbacks");
        NetworkManagerRegistry.UpdateAll();
        _hostNetworkMs = (System.Diagnostics.Stopwatch.GetTimestamp() - _hostTs) * _hostMspt;

        long _engineTs = System.Diagnostics.Stopwatch.GetTimestamp();
        double startCost = (_engineTs - began) * _hostMspt;
        if (double.IsFinite(startCost))
            _startCostMs += (startCost - _startCostMs) * 0.1;
        Lumora.Core.Logging.MainThreadWatch.SetStage("world update");
        worldFinished = !_decoupler.Probing && RunWorldFrame(deadline);
        _hostEngineMs = (System.Diagnostics.Stopwatch.GetTimestamp() - _engineTs) * _hostMspt;
        return hostPreMs;
    }

    // a world frame finished, everything that reads its finished state. telemetry once a display frame
    private void LandWorldFrame(double delta, bool telemetry)
    {
        using var frameStage = Lumora.Core.Logging.MainThreadWatch.Enter("view, overlays and telemetry");
        _stepper?.DrainPosted();
        if (telemetry)
        {
            UpdateGodotMetrics(delta);
            SendDebugPerf(delta);
            SendDebugMemory(delta);
            SendDebugRenderProfile(delta);
            SendDebugNetwork(delta);
        }

        Lumora.Godot.Hooks.LightHook.AdvanceLightFades(delta);
        _headOutput?.UpdatePositioning(_engine);
        // your tracked parts as this frame left them, the latch moves them on from here every view frame
        // the origin, what rides with you and the latch bases all go over to this frame here in one step, nothing
        // draws between them or the dash and the menu part from the view -xlinka
        Lumora.Godot.Hooks.ViewBlend.Landed();
        Lumora.Godot.Hooks.ViewLatch.Capture(_engine, _xrOrigin ??= GetNodeOrNull<Node3D>("%XROrigin3D"));
        _dashOverlay?.Tick(_engine);
        _chatOverlay?.Tick(_engine);
        _loadingOverlay?.Tick(_engine);
        _noticeOverlay?.Tick(_engine);
        ViewportReadings.FollowCamera(_headOutput?.ActiveCamera, telemetry, Lumora.Core.EngineSettings.ReduceFlashing);
        _soundArrows.Tick(_headOutput?.ActiveCamera, _engine?.WorldManager?.FocusedWorld?.Audio);
#if GODOT_PC
        if (ShouldUseSteam())
            SteamDeckBridge.Tick(_inputInterface, GetViewport());
#endif
    }

    // a chained frame wants at least this much of the share left, under it the start costs more than it gets done
    private const double ChainFloorMs = 1.0;
    // when the slice the open world frame was resumed with runs out, 0 = none
    private long _sliceEnds;
    private long _chainedFrames;

    // what the platform pumps and the input read cost before a world frame, smoothed
    private double _startCostMs = 0.3;

    // Chain only when view-first scheduling can finish a display frame sooner. Otherwise starting early merely samples input before the next frame's presses. - xlinka
    private bool ChainLandsSooner()
    {
        if (!_decoupler.ViewFirst || _sliceEnds == 0 || !CanThreadWorld() || _decoupler.Probing)
            return false;
        double room = (_sliceEnds - System.Diagnostics.Stopwatch.GetTimestamp()) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        if (room < ChainFloorMs)
            return false;
        room -= _startCostMs;
        double work = _decoupler.LastWorldWorkMs, slice = _decoupler.SliceMs;
        if (!(work > 0.0) || !(slice > 0.0) || !double.IsFinite(work) || !double.IsFinite(slice))
            return false;
        return System.Math.Ceiling(System.Math.Max(0.0, work - room) / slice) < System.Math.Ceiling(work / slice);
    }

    // THE WORLD FRAME AND THE VIEW. -xlinka
    // a calm world runs here on main exactly as it always has. a frame at risk of running long, a load or a run of slow
    // frames, goes to the world thread so it can park at a safe point and let the view draw on, see FrameDecoupler
    private WorldStepper? _stepper;
    private readonly FrameDecoupler _decoupler = new();
    private readonly EngineNodeHold _nodeHold = new();
    private double _worldAdvance;
    private int _advanceFrames;
    private int _vrLoadFramesLeft;
    private double _worldFrameDelta;
    // the last world frame ran where it can park
    private bool _worldThreaded;
    private Action? _worldFrame;
    private Node? _dashboardToggle;
    private Node? _sessionThumbnails;

    private bool RunWorldFrame(long deadline = 0)
    {
        // one view frame since the last world frame is the old single advance untouched, more get the catch-up ceiling
        double engineDelta = _advanceFrames <= 1 ? _worldAdvance : System.Math.Min(_worldAdvance, _stepPacer.MaxAdvance);
        _worldAdvance = 0.0;
        _advanceFrames = 0;
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        _decoupler.FrameStarted(started);
        bool pcVr = Lumora.Godot.Hooks.ViewLatch.On && !Lumora.Core.Engine.UseConstrainedResources;
        bool loading = (pcVr || _stepper != null) && WorldAtRisk();
        // First draws still compile pipelines after focus switches. A long frame shouldn't use up the grace period.
        if (!pcVr)
            _vrLoadFramesLeft = 0;
        else if (loading)
            _vrLoadFramesLeft = 30;
        Lumora.Core.Engine.PaceVrLoads = _vrLoadFramesLeft > 0;
        if (!loading && _vrLoadFramesLeft > 0)
            _vrLoadFramesLeft--;
        if (_stepper == null || _engine == null || !_decoupler.ShouldThread(CanThreadWorld(), loading))
        {
            _worldThreaded = false;
            // engine update already does one input pass, don't call InputInterface.UpdateInputs again here
            Lumora.Godot.Hooks.ViewLatch.NoteInput();
            _engine?.Update(engineDelta);
            _engine?.LateUpdate(engineDelta);
            _decoupler.FrameFinished(System.Diagnostics.Stopwatch.GetTimestamp());
            return true;
        }
        // this frame can park, what it moves waits for it to land, see ViewBlend
        _worldThreaded = true;
        Lumora.Godot.Hooks.ViewBlend.On = true;
        // the input snapshot, the drivers read the platform here on main and the frame reads what they wrote
        Lumora.Godot.Hooks.ViewLatch.NoteInput();
        _engine.CaptureInput(engineDelta);
        _worldFrameDelta = engineDelta;
        _sliceEnds = deadline != 0 ? deadline : _decoupler.StartDeadline(started);
        _stepper.Begin(_worldFrame ??= RunEngineFrame, _sliceEnds);
        var outcome = _stepper.Pump();
        _decoupler.Lent((System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
        return SettleWorldFrame(outcome);
    }

    // world thread
    private void RunEngineFrame()
    {
        _engine?.Update(_worldFrameDelta);
        _engine?.LateUpdate(_worldFrameDelta);
    }

    private bool ContinueWorldFrame()
    {
        _decoupler.ViewFrameWhileOpen();
        // from the resume to the end of the pump main has lent its role out and touches nothing
        long resumed = System.Diagnostics.Stopwatch.GetTimestamp();
        _sliceEnds = _decoupler.SliceDeadline(resumed);
        _stepper!.Resume(_sliceEnds);
        var outcome = _stepper.Pump();
        _decoupler.Lent((System.Diagnostics.Stopwatch.GetTimestamp() - resumed) * 1000.0 / System.Diagnostics.Stopwatch.Frequency);
        return SettleWorldFrame(outcome);
    }

    private bool SettleWorldFrame(WorldStepper.Outcome outcome)
    {
        if (outcome == WorldStepper.Outcome.Parked)
        {
            _decoupler.Parked();
            _nodeHold.Suspend(EngineFacingNodes());
            return false;
        }
        _nodeHold.Restore();
        _decoupler.FrameFinished(System.Diagnostics.Stopwatch.GetTimestamp());
        return true;
    }

    // the world thread runs a frame holding godots main thread role, see WorldThreadGlue, so tree adds, physics
    // queries, the render device and the loaders all take it for main. a phones touches cant sit out a parked frame
    // and a hand over that ever went wrong keeps the world on main -xlinka
    // one world step per drawn frame on a headset and a monitor alike, nothing on screen runs ahead of the world. the
    // headroom comes from the render thread drawing the last frame beside this one, so the world stays on main and
    // never parks - xlinka
    private bool CanThreadWorld() => false;

    // the refreshes a frame took in whole periods, never more than the engine's catch up ceiling
    private double HeadsetAdvance(double wallMs, double fallback)
    {
        double period = ViewPeriodMs();
        if (!(period > 0.0) || !(wallMs > 0.0) || !double.IsFinite(wallMs))
            return fallback;
        int refreshes = System.Math.Max(1, (int)System.Math.Round(wallMs / period));
        return System.Math.Min(refreshes * period / 1000.0, _stepPacer.MaxAdvance);
    }

    private bool WorldAtRisk()
    {
        var manager = _engine?.WorldManager;
        if (manager == null)
            return false;
        if (manager.PendingFocusWorld != null || _engine!.WorldLoadingService?.IsLoading == true || manager.AnyWorldLoading())
            return true;
        var focused = manager.FocusedWorld;
        return focused != null && !focused.IsDestroyed && focused.IsDrainingArrival;
    }

    private readonly ViewFrameClock _viewClock = new();
    private readonly XrPacingWatch _xrPacing = new();
    private MainThreadStages? _mainThreadStages;
    private Node3D? _xrOrigin;
    private double _xrPeriodMs;
    private int _xrPeriodIn;

    // a headset with a running session paces the frame, its display period sets the world step. the render thread
    // model does not matter here - xlinka
    private bool HeadsetPacesView()
    {
        if (_xrViewport == null || !GodotObject.IsInstanceValid(_xrViewport) || !_xrViewport.UseXR)
            return false;
        // the period read every few frames, a refresh change lands within a tenth of a second
        if (--_xrPeriodIn <= 0)
        {
            _xrPeriodIn = 8;
            _xrPeriodMs = XrDisplayPeriodMs(out long displayTimeNs);
            _xrPacing.Runtime(displayTimeNs, _xrPeriodMs);
            if (_xrPeriodMs > 0.0 && _openXRInterface is { } xr && xr.DisplayRefreshRate <= 1f)
                Lumora.Core.Engine.SetDisplayRefreshRate(1000.0 / _xrPeriodMs);
        }
        return _xrPeriodMs > 0.0;
    }

    private void ReportXrPacing(XrPacingWatch.Sample sample)
    {
        if (_openXRInterface == null || !GodotObject.IsInstanceValid(_openXRInterface)
            || !_openXRInterface.IsInitialized() || _xrApi == null || !_xrApi.IsRunning())
            return;

        var line = new System.Text.StringBuilder(320);
        string gap = sample.FrameGapMs >= 0.0
            ? sample.FrameGapMs.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " ms"
            : "unavailable";
        line.Append(System.Globalization.CultureInfo.InvariantCulture,
            $"XrPacing: {1000.0 / sample.FrameMs:0.0} fps, frame {sample.FrameMs:0.00} ms, frame gap {gap}; "
            + $"runtime period {sample.RuntimePeriodMs:0.00} ms, display-time step {sample.DisplayStepMs:0.00} ms, advertised {_openXRInterface.DisplayRefreshRate:0.0} Hz; "
            + $"cap {(global::Godot.Engine.MaxFps)}, render thread {(RenderThreadModel.Separate ? "separate" : "main")}, focused {_xrIsFocused}; "
            // after F8 the session stays. an engine with xr-desktop-idle takes the headset frame loop off then, on an older
            // one its frame wait still paces every frame of the desktop view - xlinka
            + $"{(_xrModeManager != null && GodotObject.IsInstanceValid(_xrModeManager) && !_xrModeManager.IsVRActive ? (_xrModeManager.FrameLoopResting ? "desktop mode, the headset frame loop rests, nothing waits on headset frames; " : "desktop mode, the headset session's frame wait still paces the window; ") : string.Empty)}"
            + $"low processor {OS.LowProcessorUsageMode}, sleep {OS.LowProcessorUsageModeSleepUsec} us; {DisplayServer.GetName()} window vsync ");
        var windows = DisplayServer.GetWindowList();
        for (int i = 0; i < windows.Length; i++)
        {
            if (i > 0)
                line.Append(", ");
            line.Append(windows[i]).Append(':').Append(DisplayServer.WindowGetVsyncMode(windows[i]));
        }
        LumoraLogger.Log(line.ToString());
    }

    // what the view should hold, the display rate or a lower frame cap
    private static double ViewPeriodMs()
    {
        double period = Lumora.Core.Engine.DisplayFrameMs;
        int cap = global::Godot.Engine.MaxFps;
        return cap > 0 ? System.Math.Max(period, 1000.0 / cap) : period;
    }

    // the screen's cursor and camera publisher, none in a headset - xlinka
    private Lumora.Source.Input.DesktopInput? _desktopView;

    private Lumora.Source.Input.DesktopInput? DesktopView()
    {
        if (_inputInterface?.IsVRActive == true)
            return null;
        if ((_desktopView == null || !GodotObject.IsInstanceValid(_desktopView))
            && _xrModeManager != null && GodotObject.IsInstanceValid(_xrModeManager))
            _desktopView = _xrModeManager.GetNodeOrNull<Lumora.Source.Input.DesktopInput>("DesktopInput");
        return _desktopView != null && GodotObject.IsInstanceValid(_desktopView) ? _desktopView : null;
    }

    // see EngineNodeHold
    private IEnumerable<Node?> EngineFacingNodes()
    {
        if (_xrModeManager != null && GodotObject.IsInstanceValid(_xrModeManager))
        {
            yield return _xrModeManager.GetNodeOrNull("DesktopInput");
            yield return _xrModeManager.GetNodeOrNull("DesktopCameraController");
        }
        yield return _dashboardToggle;
        yield return _sessionThumbnails;
        yield return GetTree()?.Root?.GetNodeOrNull("AvatarPictures");
    }

    // shutdown never tears the engine down under a frame still open on the world thread
    private void FinishWorldThread()
    {
        var stepper = _stepper;
        if (stepper == null)
            return;
        stepper.Finish(10000);
        _nodeHold.Restore();
        stepper.Dispose();
        _stepper = null;
    }

    // godots own frame in stages: nodes after ours and deferred calls, draw and present, the gap to the next frame, the
    // physics step, nodes before ours. a stage reads as godots alone, our hook code inside it is taken out and listed
    // with the renderer on its own thread post draw lands on main deferred a flush later and the split means nothing,
    // so it stays off -xlinka
    private int _mainThreadId;
    private bool _stagesValid;
    private long _tsRunnerEnd, _tsPreDraw, _tsPostDraw, _tsPhysics, _tsProcess;
    private double _runnerMs;
    private readonly double[] _stageMs = { -1, -1, -1, -1, -1 };

    // main only meets a collector stop at its next managed call, and post draw and the pass stamps in the cameras
    // render are ours, so a whole stop read as godot drawing. each stage hands its share to its own row -xlinka
    private long _stagePauseTicks;

    private void ChargeStagePause()
    {
        long pause = System.GC.GetTotalPauseDuration().Ticks;
        long paused = pause - _stagePauseTicks;
        _stagePauseTicks = pause;
        if (paused > 0)
            Lumora.Godot.Hooks.GodotSideCost.AddCollectorPause(paused / (double)System.TimeSpan.TicksPerMillisecond);
    }

    private void HookFrameStages()
    {
        _mainThreadId = System.Environment.CurrentManagedThreadId;
        _stagesValid = !RenderThreadModel.Separate;
        _stagePauseTicks = System.GC.GetTotalPauseDuration().Ticks;
        Lumora.Godot.Hooks.GodotSideCost.Enabled = true;
        var tree = GetTree();
        tree.PhysicsFrame += OnStagePhysics;
        tree.ProcessFrame += OnStageProcess;
        RenderingServer.FramePreDraw += OnStagePreDraw;
        RenderingServer.FramePostDraw += OnStagePostDraw;
    }

    private bool StageOnMain()
    {
        if (System.Environment.CurrentManagedThreadId == _mainThreadId)
            return true;
        _stagesValid = false;
        return false;
    }

    // several physics steps can run in one frame, the stage starts at the first
    private void OnStagePhysics()
    {
        if (!StageOnMain() || _tsPhysics != 0)
            return;
        _tsPhysics = System.Diagnostics.Stopwatch.GetTimestamp();
        ChargeStagePause();
        Lumora.Godot.Hooks.GodotSideCost.EnterStage(Lumora.Godot.Hooks.GodotSideCost.Stage.Physics);
    }

    private void OnStageProcess()
    {
        if (!StageOnMain())
            return;
        _tsProcess = System.Diagnostics.Stopwatch.GetTimestamp();
        ChargeStagePause();
        Lumora.Godot.Hooks.GodotSideCost.EnterStage(Lumora.Godot.Hooks.GodotSideCost.Stage.Before);
    }

    private void OnStagePreDraw()
    {
        if (!StageOnMain())
            return;
        _tsPreDraw = System.Diagnostics.Stopwatch.GetTimestamp();
        ChargeStagePause();
        Lumora.Godot.Hooks.GodotSideCost.EnterStage(Lumora.Godot.Hooks.GodotSideCost.Stage.Draw);
    }

    private void OnStagePostDraw()
    {
        if (!StageOnMain())
            return;
        _tsPostDraw = System.Diagnostics.Stopwatch.GetTimestamp();
        ChargeStagePause();
        Lumora.Godot.Hooks.GodotSideCost.EnterStage(Lumora.Godot.Hooks.GodotSideCost.Stage.Between);
    }

    // -1 for a frame the stages didn't see whole, a skipped draw or the first frame
    private void CloseFrameStages(long frameStart)
    {
        bool whole = _stagesValid && _tsRunnerEnd != 0 && _tsPreDraw > _tsRunnerEnd && _tsPostDraw >= _tsPreDraw
            && _tsProcess >= _tsPostDraw && frameStart >= _tsProcess;
        ChargeStagePause();
        Lumora.Godot.Hooks.GodotSideCost.EndFrame();
        if (whole)
        {
            double mspt = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            long physicsStart = _tsPhysics > _tsPostDraw && _tsPhysics <= _tsProcess ? _tsPhysics : _tsProcess;
            SetStage(Lumora.Godot.Hooks.GodotSideCost.Stage.After, (_tsPreDraw - _tsRunnerEnd) * mspt);
            SetStage(Lumora.Godot.Hooks.GodotSideCost.Stage.Draw, (_tsPostDraw - _tsPreDraw) * mspt);
            SetStage(Lumora.Godot.Hooks.GodotSideCost.Stage.Between, (physicsStart - _tsPostDraw) * mspt);
            SetStage(Lumora.Godot.Hooks.GodotSideCost.Stage.Physics, (_tsProcess - physicsStart) * mspt);
            SetStage(Lumora.Godot.Hooks.GodotSideCost.Stage.Before, (frameStart - _tsProcess) * mspt);
        }
        else
        {
            System.Array.Fill(_stageMs, -1.0);
        }
        _tsRunnerEnd = 0;
        _tsPhysics = 0;
    }

    private void SetStage(Lumora.Godot.Hooks.GodotSideCost.Stage stage, double ms)
        => _stageMs[(int)stage] = System.Math.Max(0.0, ms - Lumora.Godot.Hooks.GodotSideCost.LastOursIn(stage));

    private void KeepEyesOffFilmedAlone()
    {
        uint alone = Lumora.Godot.Helpers.RenderHelper.FilmedAloneBits;
        if (alone == _eyesSkipFilmedAlone)
            return;
        if (_mainCamera != null && GodotObject.IsInstanceValid(_mainCamera))
            _mainCamera.CullMask = (_mainCamera.CullMask | _eyesSkipFilmedAlone) & ~alone;
        if (_xrEyeCamera != null && GodotObject.IsInstanceValid(_xrEyeCamera))
            _xrEyeCamera.CullMask = (_xrEyeCamera.CullMask | _eyesSkipFilmedAlone) & ~alone;
        _eyesSkipFilmedAlone = alone;
    }

    private double _hostNetworkMs;
    private double _hostEngineMs;
    private double _hostTailMs;
    private long _frameStartTs;
    private double _wallFrameMs;

    public override void _Input(InputEvent @event)
    {
        using var godotSideCost = global::Lumora.Godot.Hooks.GodotSideCost.Time("input events (runner)");
        base._Input(@event);

        if (!_engineInitialized)
            return;

        _mouseDriver?.HandleInputEvent(@event);
        _keyboardDriver?.HandleInputEvent(@event);
    }

    private void OnEnginePanic(Exception ex)
    {
        LumoraLogger.Error($"ENGINE PANIC: {ex.Message}");
        LumoraLogger.Error($"Stack trace: {ex.StackTrace}");
        _shutdownRequested = true;
    }

    private void OnEngineShutdown()
    {
        LumoraLogger.Log("Engine shutdown requested");
        _shutdownRequested = true;
    }

    // tree quit is deferred so it runs at a safe point, not mid engine update
    private void OnQuitRequested()
    {
        LumoraLogger.Log("LumoraEngineRunner: Quit requested; closing application");
        Callable.From(() => GetTree().Quit()).CallDeferred();
    }


    // fewer broader connectors, called before engine initialization
    private void RegisterHooks()
    {
        LumoraLogger.Debug("Registering Godot hooks...");
        GodotHookRegistry.RegisterAll();

        LumoraLogger.Log("Hook registration complete");
    }

    // only the debug sends read these
    private void UpdateGodotMetrics(double delta)
    {
        if (_debugUdpSender == null || _engine?.WorldManager?.FocusedWorld == null) return;

        var metrics = _engine.WorldManager.FocusedWorld.Metrics;
        var perfMonitor = Performance.Singleton;

        metrics.GodotFps = perfMonitor.GetMonitor(Performance.Monitor.TimeFps);
        if (metrics.GodotFps <= 0)
        {
            metrics.GodotFps = global::Godot.Engine.GetFramesPerSecond();
        }
        metrics.GodotFrameTimeMs = metrics.GodotFps > 0 ? 1000.0 / metrics.GodotFps : delta * 1000.0;

        // godot's TimeProcess is CPU process time, not GPU render time
        metrics.RenderTimeMs = perfMonitor.GetMonitor(Performance.Monitor.TimeProcess) * 1000.0;
        metrics.PhysicsTimeMs = perfMonitor.GetMonitor(Performance.Monitor.TimePhysicsProcess) * 1000.0;

        metrics.VideoMemoryBytes = (long)perfMonitor.GetMonitor(Performance.Monitor.RenderVideoMemUsed);

        metrics.GodotObjectCount = (int)perfMonitor.GetMonitor(Performance.Monitor.ObjectCount);
        metrics.GodotNodeCount = (int)perfMonitor.GetMonitor(Performance.Monitor.ObjectNodeCount);
    }

    private void SendDebugPerf(double delta)
    {
        if (_debugUdpSender == null || _engine?.WorldManager?.FocusedWorld == null)
        {
            return;
        }

        _debugPerfTimer += delta;
        if (_debugPerfTimer < DebugPerfSendIntervalSec)
        {
            return;
        }
        _debugPerfTimer = 0;

        var world = _engine.WorldManager.FocusedWorld;
        var metrics = world.Metrics;
        var fps = world.LocalUser?.FPS.Value ?? (float)global::Godot.Engine.GetFramesPerSecond();

        var frameTime = (float)_wallFrameMs;

        _debugUdpSender.SendPerf(
            fps,
            frameTime,
            (float)metrics.RenderTimeMs,
            (float)metrics.PhysicsTimeMs,
            world.WorldName.Value ?? "Unnamed",
            metrics.SlotCount,
            metrics.ComponentCount,
            world.GetAllUsers().Count,
            GC.GetTotalMemory(false),
            metrics.VideoMemoryBytes,
            metrics.GodotObjectCount,
            metrics.GodotNodeCount);
    }

    private void SendDebugMemory(double delta)
    {
        if (_debugUdpSender == null || _engine?.WorldManager?.FocusedWorld == null)
        {
            return;
        }

        var world = _engine.WorldManager.FocusedWorld;
        StepMemoryWalk(world);

        _debugMemoryTimer += delta;
        if (_debugMemoryTimer < DebugMemorySendIntervalSec)
        {
            return;
        }
        _debugMemoryTimer = 0;

        var metrics = world.Metrics;

        var gcBytes = GC.GetTotalMemory(false);
        var gcInfo = GC.GetGCMemoryInfo();
        var committedBytes = gcInfo.TotalCommittedBytes > 0 ? gcInfo.TotalCommittedBytes : gcBytes;

        long workingSetBytes = 0;
        long privateBytes = 0;

        // twice a second on the frame, the Process class walks the whole machine for this
        if (!Lumora.Core.OwnProcessMemory.TryRead(out workingSetBytes, out privateBytes, out _))
        {
            try
            {
                using var process = Process.GetCurrentProcess();
                workingSetBytes = process.WorkingSet64;
                privateBytes = process.PrivateMemorySize64;
            }
            catch
            {
                // process metrics can fail in restricted environments, ignore
            }
        }

        var breakdown = _memoryBreakdown;
        _memoryWalkWanted = true;
        var estimatedBytes = breakdown.Sum(x => x.bytes);
        var topComponents = breakdown
            .OrderByDescending(x => x.bytes)
            .Take(24)
            .ToList();

        _debugUdpSender.SendMemory(
            committedBytes,
            gcBytes,
            GC.CollectionCount(0),
            GC.CollectionCount(1),
            GC.CollectionCount(2),
            estimatedBytes,
            workingSetBytes,
            privateBytes,
            metrics.VideoMemoryBytes,
            metrics.GodotObjectCount,
            metrics.GodotNodeCount,
            topComponents);
    }

    // ViewportSetMeasureRenderTime only under --Lumora-Debug cos Godot has to fence the GPU for it -xlinka
    private readonly Dictionary<Rid, ViewportReadings> _viewportReadings = new();
    private readonly HashSet<Rid> _viewportsSeen = new();
    private readonly List<Lumora.Core.UpdateManager.ProfileEntry> _hookCostBuffer = new();
    private readonly List<(string Name, double Ms, int Calls)> _godotSideBuffer = new();
    private readonly List<SubViewport> _liveViewportBuffer = new();
    private readonly List<DebugUdpSender.FrameViewport> _viewportStatsBuffer = new();
    private readonly List<Lumora.Core.Input.InputInterface.ReceiverProfileEntry> _receiverProfileBuffer = new();
    private readonly double[] _gpuPassBuffer = new double[ViewportReadings.PassCount];

    private void SendDebugFrame(double delta)
    {
        if (_debugUdpSender == null || _engine?.WorldManager?.FocusedWorld == null)
        {
            return;
        }

        // wall time, godots delta stops at 133 ms so a stall only went out when the timer was already near due, about
        // half of them never reached the profile -xlinka
        _debugFrameTimer += System.Math.Max(delta, _wallFrameMs / 1000.0);
        if (_debugFrameTimer < DebugPerfSendIntervalSec)
        {
            return;
        }
        _debugFrameTimer = 0;

        var world = _engine.WorldManager.FocusedWorld;
        var profile = world.LastFrameProfile;
        var enginePhases = _engine.LastEnginePhases;

        var perf = Performance.Singleton;

        Rid viewport = GetViewport()?.GetViewportRid() ?? default;
        double renderCpuMs = 0.0, renderGpuMs = 0.0;
        long drawsVisible = 0, drawsShadow = 0, drawsCanvas = 0, objectsVisible = 0, objectsShadow = 0;

        _viewportsSeen.Clear();
        System.Array.Fill(_gpuPassBuffer, -1.0);
        if (viewport.IsValid)
        {
            var main = Readings(viewport);
            main.Passes = true;
            for (int pass = 0; pass < ViewportReadings.PassCount; pass++)
                _gpuPassBuffer[pass] = main.PassMs(pass);
            renderCpuMs = main.CpuMs;
            renderGpuMs = main.GpuMs;
            drawsVisible = main.DrawsVisible;
            drawsShadow = main.DrawsShadow;
            drawsCanvas = main.DrawsCanvas;
            objectsVisible = main.ObjectsVisible;
            objectsShadow = main.ObjectsShadow;
        }

        _liveViewportBuffer.Clear();
        Lumora.Godot.Hooks.RenderTextureHook.CollectLiveViewports(_liveViewportBuffer);
        _viewportStatsBuffer.Clear();
        _viewportStatsBuffer.Add(new DebugUdpSender.FrameViewport("main", drawsVisible + drawsShadow + drawsCanvas,
            renderGpuMs, renderCpuMs));
        foreach (var sub in _liveViewportBuffer)
        {
            var rid = sub.GetViewportRid();
            if (!rid.IsValid)
                continue;
            var readings = Readings(rid);
            var size = sub.Size;
            _viewportStatsBuffer.Add(new DebugUdpSender.FrameViewport(
                $"{sub.Name} {size.X}x{size.Y}",
                readings.DrawsVisible + readings.DrawsShadow + readings.DrawsCanvas,
                readings.GpuMs,
                readings.CpuMs));
        }
        if (_viewportReadings.Count > _viewportsSeen.Count)
        {
            foreach (var rid in _viewportReadings.Keys.ToList())
                if (!_viewportsSeen.Contains(rid))
                    _viewportReadings.Remove(rid);
        }

        // VMA's own accounting, closer to the truth than RenderingInfo totals, plus the drivers one-frame report
        // device is null on Compatibility and under --headless so all of it stays zero there
        long gpuTexture = 0, gpuBuffer = 0, gpuTotal = 0, driverAllocs = 0, driverMem = 0;
        string perfReport = string.Empty;
        var device = RenderingServer.GetRenderingDevice();
        if (device != null)
        {
            gpuTexture = (long)device.GetMemoryUsage(RenderingDevice.MemoryType.Textures);
            gpuBuffer = (long)device.GetMemoryUsage(RenderingDevice.MemoryType.Buffers);
            gpuTotal = (long)device.GetMemoryUsage(RenderingDevice.MemoryType.Total);
            driverAllocs = (long)device.GetDriverAllocationCount();
            driverMem = (long)device.GetDriverTotalMemory();
            perfReport = device.GetPerfReport() ?? string.Empty;
        }

        _hookCostBuffer.Clear();
        world.UpdateManager?.CollectHookCost(_hookCostBuffer);
        var topHooks = _hookCostBuffer
            .OrderByDescending(e => e.Ms)
            .Take(24)
            .Select(e => (e.Name, e.Ms, e.Count));

        Lumora.Godot.Hooks.GodotSideCost.CollectLast(_godotSideBuffer);
        double oursGodot = 0.0;
        foreach (var entry in _godotSideBuffer)
            oursGodot += entry.Ms;
        var topGodotSide = _godotSideBuffer
            .OrderByDescending(e => e.Ms)
            .Take(24)
            .Select(e => (e.Name, e.Ms, e.Calls));

        _debugUdpSender.SendFrame(new DebugUdpSender.FramePacket
        {
            GodotAfterMs = _stageMs[(int)Lumora.Godot.Hooks.GodotSideCost.Stage.After],
            GodotDrawMs = _stageMs[(int)Lumora.Godot.Hooks.GodotSideCost.Stage.Draw],
            GodotBetweenMs = _stageMs[(int)Lumora.Godot.Hooks.GodotSideCost.Stage.Between],
            GodotPhysicsMs = _stageMs[(int)Lumora.Godot.Hooks.GodotSideCost.Stage.Physics],
            GodotBeforeMs = _stageMs[(int)Lumora.Godot.Hooks.GodotSideCost.Stage.Before],
            RunnerMs = _runnerMs,
            OursGodotMs = oursGodot,
            GodotSideCosts = topGodotSide,
            HostNetworkMs = _hostNetworkMs,
            HostEngineMs = _hostEngineMs,
            HostTailMs = _hostTailMs,
            EngineInputMs = enginePhases.InputMs,
            EngineCoroutinesMs = enginePhases.CoroutinesMs,
            EngineFixedMs = enginePhases.FixedMs,
            EngineAssetsMs = enginePhases.AssetsMs,
            CpuFrameMs = _wallFrameMs,
            WorldTotalMs = profile.TotalMs,
            SyncMs = profile.SyncMs,
            PreMs = profile.PreMs,
            CompMs = profile.CompMs,
            ChangeMs = profile.ChangeMs,
            HooksMs = profile.HooksMs,
            EndMs = profile.EndMs,
            LateMs = profile.LateMs,
            ScriptsMs = profile.ScriptsMs,
            RenderCpuMs = renderCpuMs,
            RenderGpuMs = renderGpuMs,
            FrameSetupCpuMs = RenderingServer.GetFrameSetupTimeCpu(),
            DrawsVisible = drawsVisible,
            DrawsShadow = drawsShadow,
            DrawsCanvas = drawsCanvas,
            ObjectsVisible = objectsVisible,
            ObjectsShadow = objectsShadow,
            GpuTextureBytes = gpuTexture,
            GpuBufferBytes = gpuBuffer,
            GpuTotalBytes = gpuTotal,
            OrphanNodes = (long)perf.GetMonitor(Performance.Monitor.ObjectOrphanNodeCount),
            StaticMemBytes = (long)perf.GetMonitor(Performance.Monitor.MemoryStatic),
            PhysicsActiveObjects = (long)perf.GetMonitor(Performance.Monitor.Physics3DActiveObjects),
            PhysicsCollisionPairs = (long)perf.GetMonitor(Performance.Monitor.Physics3DCollisionPairs),
            PhysicsIslands = (long)perf.GetMonitor(Performance.Monitor.Physics3DIslandCount),
            PipeCanvas = PipelineDelta(0, perf, Performance.Monitor.PipelineCompilationsCanvas),
            PipeMesh = PipelineDelta(1, perf, Performance.Monitor.PipelineCompilationsMesh),
            PipeSurface = PipelineDelta(2, perf, Performance.Monitor.PipelineCompilationsSurface),
            PipeDraw = PipelineDelta(3, perf, Performance.Monitor.PipelineCompilationsDraw),
            PipeSpecialization = PipelineDelta(4, perf, Performance.Monitor.PipelineCompilationsSpecialization),
            DriverAllocationCount = driverAllocs,
            DriverTotalMemBytes = driverMem,
            PerfReport = perfReport,
            HookCosts = topHooks,
            Viewports = _viewportStatsBuffer,
            GpuPassMs = _gpuPassBuffer,
            OtherWorldsMs = OtherWorldsMs(world),
        });

        _pipelineBaselineTaken = true;
    }

    // every world but the focused one, a world loading behind the one shown can take 60 ms of a frame while the
    // focused worlds own numbers say 1 ms
    private double OtherWorldsMs(World focused)
    {
        double ms = 0.0;
        try
        {
            var worlds = _engine?.WorldManager?.Worlds;
            if (worlds == null)
                return 0.0;
            for (int i = 0; i < worlds.Count; i++)
            {
                var other = worlds[i];
                if (other != null && !ReferenceEquals(other, focused) && !other.IsDestroyed)
                    ms += other.LastFrameProfile.TotalMs;
            }
        }
        catch (ArgumentOutOfRangeException)
        {
            // a world came or went mid read, the next sample has it
        }
        return ms;
    }

    // PipelineCompilations monitors are CUMULATIVE lifetime counters not per-frame, obviously
    // report the delta, nonzero means the driver compiled something THIS sample -xlinka
    private readonly long[] _lastPipelineCounts = new long[5];
    private bool _pipelineBaselineTaken;

    private long PipelineDelta(int index, PerformanceInstance perf, Performance.Monitor monitor)
    {
        long current = (long)perf.GetMonitor(monitor);
        long previous = _lastPipelineCounts[index];
        _lastPipelineCounts[index] = current;
        // first sample has nothing to subtract and the startup compiles aren't news
        if (!_pipelineBaselineTaken)
            return 0;
        return current > previous ? current - previous : 0;
    }

    // per viewport, has to be switched on before it reports. costs a GPU fence so only under --Lumora-Debug and once per viewport
    private ViewportReadings Readings(Rid viewport)
    {
        _viewportsSeen.Add(viewport);
        if (!_viewportReadings.TryGetValue(viewport, out var readings))
        {
            readings = new ViewportReadings(viewport, counts: true);
            _viewportReadings[viewport] = readings;
        }
        readings.Refresh();
        return readings;
    }

    private void SendDebugRenderProfile(double delta)
    {
        if (_debugUdpSender == null || _engine?.WorldManager?.FocusedWorld == null)
        {
            return;
        }

        _debugRenderProfileTimer += delta;
        if (_debugRenderProfileTimer < DebugPerfSendIntervalSec)
        {
            return;
        }
        _debugRenderProfileTimer = 0;

        _debugUdpSender.SendRenderStats(
            (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalDrawCallsInFrame),
            (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalPrimitivesInFrame),
            (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TotalObjectsInFrame),
            (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.TextureMemUsed),
            (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.BufferMemUsed),
            (long)RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.VideoMemUsed));

        // latest frame update profile by component type AND by slot, top entries by cost
        var updateManager = _engine.WorldManager.FocusedWorld.UpdateManager;
        if (updateManager != null)
        {
            _profByTypeBuffer.Clear();
            _profBySlotBuffer.Clear();
            updateManager.CollectProfile(_profByTypeBuffer, _profBySlotBuffer);

            _receiverProfileBuffer.Clear();
            _engine.InputInterface?.CollectReceiverProfile(_receiverProfileBuffer);
            foreach (var entry in _receiverProfileBuffer)
                _profByTypeBuffer.Add(new Lumora.Core.UpdateManager.ProfileEntry(entry.Name, entry.Ms, entry.Count));

            var topComponents = _profByTypeBuffer
                .OrderByDescending(e => e.Ms)
                .Take(40)
                .Select(e => (e.Name, e.Ms, e.Count));
            var topSlots = _profBySlotBuffer
                .OrderByDescending(e => e.Ms)
                .Take(40)
                .Select(e => (e.Name, e.Ms, e.Count));

            _debugUdpSender.SendProfile(topComponents, topSlots);
        }
    }

    private void SendDebugNetwork(double delta)
    {
        if (_debugUdpSender == null || _engine?.WorldManager?.FocusedWorld == null)
        {
            return;
        }

        _debugNetworkTimer += delta;
        if (_debugNetworkTimer < DebugPerfSendIntervalSec)
        {
            return;
        }
        _debugNetworkTimer = 0;

        var world = _engine.WorldManager.FocusedWorld;
        var session = world.Session;

        // no session = offline snapshot so the Network tab shows "Local" with no traffic or rows
        if (session == null || session.IsDisposed)
        {
            _debugUdpSender.SendNetwork(
                "Local", world.WorldName.Value ?? "Unnamed", "-", "-",
                0, 0, -1, false,
                0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0,
                0, 0, 0, 0, 0, 0, 0, 0,
                Array.Empty<(string, string, string, int, bool, ulong)>());
            return;
        }

        var conns = session.Connections;
        var sync = session.Sync;
        var meta = session.Metadata;
        var assets = session.AssetTransferer;

        // every mapped connection plus the host connection on a client, might not be user-mapped yet
        var allConns = conns.GetAllConnections();
        var host = conns.HostConnection;
        if (host != null && !allConns.Contains(host))
        {
            allConns.Add(host);
        }

        var rows = new List<(string name, string transport, string endpoint, int ping, bool encrypted, ulong recvBytes)>();
        bool allEncrypted = allConns.Count > 0;
        foreach (var c in allConns)
        {
            if (c == null)
            {
                continue;
            }

            string name;
            if (conns.TryGetUser(c, out var user) && user != null)
            {
                name = user.UserName.Value ?? "(unknown)";
            }
            else
            {
                name = c == host ? "(host)" : "(pending)";
            }

            var endpoint = c.Identifier ?? c.Address?.ToString() ?? "-";
            rows.Add((name, c.TransportName, endpoint, c.Ping, c.IsEncrypted, c.ReceivedBytes));
            if (!c.IsEncrypted)
            {
                allEncrypted = false;
            }
        }

        // client = host connection ping. authority is the host so 0
        int latencyMs = world.IsAuthority ? 0 : (host?.Ping ?? -1);

        _debugUdpSender.SendNetwork(
            world.IsAuthority ? "Host" : "Client",
            world.WorldName.Value ?? "Unnamed",
            meta?.SessionId ?? "-",
            meta?.Visibility.ToString() ?? "-",
            sync?.SyncRate ?? 0,
            rows.Count,
            latencyMs,
            allEncrypted,
            sync?.TotalSentDeltas ?? 0, sync?.TotalReceivedDeltas ?? 0,
            sync?.TotalSentFulls ?? 0, sync?.TotalReceivedFulls ?? 0,
            sync?.TotalSentStreams ?? 0, sync?.TotalReceivedStreams ?? 0,
            sync?.TotalSentRawFrames ?? 0, sync?.TotalReceivedRawFrames ?? 0,
            sync?.TotalCorrections ?? 0, sync?.TotalProcessedMessages ?? 0,
            sync?.LastGeneratedDeltaChanges ?? 0,
            sync?.MessagesToProcessCount ?? 0, sync?.MessagesToTransmitCount ?? 0,
            sync?.IncomingRawCount ?? 0, sync?.PendingStreamCount ?? 0,
            assets?.UploadJobCount ?? 0, assets?.DownloadJobCount ?? 0,
            assets?.PendingAssetRequestCount ?? 0, assets?.PendingRelayCount ?? 0,
            rows);
    }

    // slice the world walk so profiling does not hitch large worlds - xlinka
    // wait for a send to consume each completed pass before starting another - xlinka
    private const double MemoryWalkBudgetMs = 0.25;
    private readonly Dictionary<Type, (int count, long bytes)> _memoryWalkTypes = new();
    private readonly Stack<Slot> _memoryWalkStack = new();
    private World? _memoryWalkWorld;
    private bool _memoryWalkWanted = true;
    private List<(string name, int count, long bytes)> _memoryBreakdown = new();

    private void StepMemoryWalk(World world)
    {
        if (!ReferenceEquals(world, _memoryWalkWorld))
        {
            _memoryWalkWorld = world;
            _memoryWalkStack.Clear();
            _memoryWalkTypes.Clear();
            _memoryBreakdown = new();
            _memoryWalkWanted = true;
        }
        if (_memoryWalkStack.Count == 0)
        {
            if (!_memoryWalkWanted || world.RootSlot == null)
                return;
            _memoryWalkWanted = false;
            _memoryWalkStack.Push(world.RootSlot);
        }

        long until = System.Diagnostics.Stopwatch.GetTimestamp()
            + (long)(MemoryWalkBudgetMs * System.Diagnostics.Stopwatch.Frequency / 1000.0);
        int steps = 0;
        while (_memoryWalkStack.Count > 0)
        {
            if ((++steps & 63) == 0 && System.Diagnostics.Stopwatch.GetTimestamp() >= until)
                return;
            var slot = _memoryWalkStack.Pop();
            if (slot == null || slot.IsDestroyed)
                continue;

            foreach (var component in slot.Components)
            {
                if (component == null)
                    continue;
                var type = component.GetType();
                var estimated = EstimateComponentMemory(type);
                _memoryWalkTypes[type] = _memoryWalkTypes.TryGetValue(type, out var existing)
                    ? (existing.count + 1, existing.bytes + estimated)
                    : (1, estimated);
            }

            foreach (var child in slot.Children)
                _memoryWalkStack.Push(child);
        }

        // keyed by type for the walk, rows are short names so two namespaces or generic arguments share one
        var byName = new Dictionary<string, (int count, long bytes)>(_memoryWalkTypes.Count, StringComparer.Ordinal);
        foreach (var entry in _memoryWalkTypes)
        {
            string name = entry.Key.Name;
            byName[name] = byName.TryGetValue(name, out var named)
                ? (named.count + entry.Value.count, named.bytes + entry.Value.bytes)
                : entry.Value;
        }
        var result = new List<(string name, int count, long bytes)>(byName.Count);
        foreach (var entry in byName)
            result.Add((entry.Key, entry.Value.count, entry.Value.bytes));
        _memoryBreakdown = result;
        _memoryWalkTypes.Clear();
    }

    private static long EstimateComponentMemory(Type type)
    {
        if (ComponentMemoryEstimateCache.TryGetValue(type, out var cached))
        {
            return cached;
        }

        long estimate = 64; // base object overhead

        var properties = type.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        foreach (var property in properties)
        {
            if (!typeof(ISyncMember).IsAssignableFrom(property.PropertyType))
            {
                continue;
            }

            var syncType = property.PropertyType;
            if (!syncType.IsGenericType)
            {
                estimate += 32;
                continue;
            }

            var valueType = syncType.GetGenericArguments().FirstOrDefault();
            if (valueType == typeof(string))
                estimate += 80;
            else if (valueType == typeof(float) || valueType == typeof(int))
                estimate += 24;
            else if (valueType == typeof(float2))
                estimate += 32;
            else if (valueType == typeof(float3))
                estimate += 40;
            else if (valueType == typeof(float4) || valueType == typeof(floatQ))
                estimate += 48;
            else if (valueType == typeof(float4x4))
                estimate += 96;
            else if (valueType == typeof(bool))
                estimate += 20;
            else if (valueType?.IsEnum == true)
                estimate += 24;
            else
                estimate += 48;
        }

        ComponentMemoryEstimateCache[type] = estimate;
        return estimate;
    }

    private void PrintSceneTree()
    {
        LumoraLogger.Debug("==========================================================");
        LumoraLogger.Debug("DEBUG: SCENE TREE DUMP");
        LumoraLogger.Debug("==========================================================");
        PrintNodeTree(GetTree().Root, 0);
        LumoraLogger.Debug("==========================================================");

        LumoraLogger.Debug($"Engine worlds count: {_engine?.WorldManager?.Worlds?.Count ?? 0}");
        if (_engine?.WorldManager?.Worlds != null)
        {
            foreach (var world in _engine.WorldManager.Worlds)
            {
                LumoraLogger.Debug($"  World: {world.WorldName.Value}");
                LumoraLogger.Debug($"    State: {world.State}");
                LumoraLogger.Debug($"    Focus: {world.Focus}");
                LumoraLogger.Debug($"    RootSlot children: {world.RootSlot?.Children.Count ?? 0}");
                if (world.RootSlot != null)
                {
                    PrintSlotTree(world.RootSlot, 4);
                }
            }
        }
        LumoraLogger.Debug("==========================================================");
    }

    private void PrintNodeTree(Node node, int indent)
    {
        string prefix = new string(' ', indent);
        LumoraLogger.Debug($"{prefix}{node.Name} ({node.GetType().Name}) - Visible: {node is CanvasItem ci && ci.Visible || node is Node3D n3d && n3d.Visible}");

        foreach (Node child in node.GetChildren())
        {
            PrintNodeTree(child, indent + 2);
        }
    }

    private void PrintSlotTree(Lumora.Core.Slot slot, int indent)
    {
        string prefix = new string(' ', indent);
        LumoraLogger.Debug($"{prefix}Slot: {slot.SlotName.Value}");
        LumoraLogger.Debug($"{prefix}  Components: {slot.Components.Count}");
        foreach (var component in slot.Components)
        {
            LumoraLogger.Debug($"{prefix}    - {component.GetType().Name}");
        }

        foreach (var child in slot.Children)
        {
            PrintSlotTree(child, indent + 2);
        }
    }

    public override void _ExitTree()
    {
        ViewportReadings.ReleaseCamera();
        _mainThreadStages?.Dispose();
        _mainThreadStages = null;
        if (DiscordManager.ExitAfterHandoff)
        {
            base._ExitTree();
            return;
        }
        // before anything the frame might still use goes away
        FinishWorldThread();
        Lumora.Core.Engine.PaceVrLoads = false;
        Lumora.Godot.Hooks.GpuTextureVariants.Shutdown();
        Lumora.Godot.Hooks.ComputePhysics.Shutdown();
        RendererQueueProbe.Shutdown();
        Lumora.Godot.Debug.RenderQueueWatch.Shutdown();
        LumoraLogger.Log("LumoraEngineRunner: Shutting down...");
        DisconnectOpenXREvents();

        // before anything else goes down. an open module keeps the bloody SRanipal service holding the cameras and the next
        // app gets BUSY
        _sranipalDriver?.Shutdown();
        _vrcFaceTrackingDriver?.Shutdown();
        _pimaxEyeDriver?.Shutdown();
        _slimeVrDriver?.Shutdown();
        _picoMotionTrackerDriver?.Shutdown();

        if (_ownsDebugConsoleLock && _debugConsoleInstanceMutex != null)
        {
            try
            {
                _debugConsoleInstanceMutex.ReleaseMutex();
            }
            catch
            {
                // lock may already be released during shutdown
            }
        }

        _debugConsoleInstanceMutex?.Dispose();
        _debugConsoleInstanceMutex = null;
        _ownsDebugConsoleLock = false;

        _debugUdpSender?.Dispose();
        // stop transports before SteamAPI shuts down, the Steam manager frees sockets and poll groups through
        // SteamNetworkingSockets calls that need the bloody API up -xlinka
        DiscordManager.Shutdown();
        NetworkManagerRegistry.StopAll();
        _engine?.Dispose();
        _headOutput?.Dispose();
#if GODOT_PC
        if (ShouldUseSteam())
            SteamManager.Shutdown();
#endif

        // console prints on the logger thread so flush whats queued here, nothing after this reaches a godot thats going
        // away
        // the log file still gets it -xlinka
        LumoraLogger.FlushToGameEngine();
        LumoraLogger.LogToGameEngine -= LogCallback;
        if (_serverMode)
            ServerBoot.Shutdown();
        LumoraLogger.Shutdown();

        base._ExitTree();
    }

    private static bool? _useSteam;

    private static bool ShouldUseSteam() => _useSteam ??= ResolveUseSteam();

    private static bool ResolveUseSteam()
    {
        if (OS.HasFeature("android"))
            return false;
        // a server only signs into Steam when its config asks, it would sign in as whoever runs Steam on that
        // machine - xlinka
        if (ServerBoot.Active && !ServerBoot.WantsSteam())
            return false;
        return !LaunchArgs.HasFlag("--no-steam");
    }

    private static async Task<IEnumerable<string>?> LookUpSession(string sessionId, System.Threading.CancellationToken cancellationToken)
    {
        using var query = new Lumora.Nexus.Cloud.BackendSessionDirectoryQuery(Lumora.Core.Networking.Session.Session.BackendSessionDirectoryUrl);
        var listing = await query.GetSessionAsync(sessionId, Lumora.Core.Networking.Session.Session.BackendAuthTokenProvider?.Invoke(), cancellationToken);
        return listing?.SessionUrls;
    }

    private static void RegisterNetworkManagers()
    {
        var lnl = new LNLNetworkManager();
        NetworkManagerRegistry.Register(lnl);
        // TCP everywhere for joiners whose network blocks UDP, QUIC only where msquic exists
        NetworkManagerRegistry.Register(new Lumora.Nexus.Transport.LNT.LNTNetworkManager());
        if (Lumora.Nexus.Transport.LNQ.LNQSupport.IsAvailable)
            NetworkManagerRegistry.Register(new Lumora.Nexus.Transport.LNQ.LNQNetworkManager());

#if GODOT_PC
        if (ShouldUseSteam() && SteamManager.Initialized)
        {
            var steam = new SteamNetworkManager();
            if (steam.Initialize())
            {
                NetworkManagerRegistry.Register(steam);
            }
            else
            {
                LumoraLogger.Warn("LumoraEngineRunner: SteamNetworkManager unavailable - falling back to LNL only");
            }
        }
#endif
    }
}
