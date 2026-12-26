// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Diagnostics;
using Lumora.Core.Logging;
using Lumora.Core.Management;
using Lumora.Core.Helpers;
using Lumora.Core.Assets;
using Lumora.Core.Coroutines;
using Lumora.Core.Physics;
using Lumora.Core.Persistence;
using Lumora.Core.Templates;
using Lumora.Nexus;
using Lumora.Nexus.Cloud.Cdn;
using Lumora.Nexus.Diagnostics;
using Lumora.Nexus.Cloud;
using Lumora.Nexus.Transport;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core;

public enum EngineState
{
    NotInitialized,
    Initializing,
    Running,
    ShuttingDown,
    Disposed,
    Failed
}

public enum SubsystemStatus
{
    Pending,
    Initializing,
    Ready,
    Failed,
    Disposed
}

public static class EngineVersion
{
    public const int Major = 0;
    public const int Minor = 1;
    public const int Patch = 0;
    public const string Suffix = "alpha";
    public static readonly string VersionString = $"{Major}.{Minor}.{Patch}-{Suffix}";
    public static readonly DateTime BuildDate = new DateTime(2024, 1, 1);
}

public class EngineMetrics
{
    private readonly Stopwatch _frameTimer = new Stopwatch();
    private readonly Queue<double> _frameTimes = new Queue<double>();
    private const int FrameTimeHistorySize = 120;

    private double _viewWindowTime;
    private int _viewWindowFrames;
    private double _viewFrameTime;
    private double _viewFps;

    public bool HasViewFrames => ViewFrameTime > 0.0;
    public double ViewFrameTime => Volatile.Read(ref _viewFrameTime);
    public double ViewFPS => Volatile.Read(ref _viewFps);

    // once per app frame, before the world clock rounds or caps its delta
    public void RecordViewFrame(double elapsedSeconds)
    {
        if (!double.IsFinite(elapsedSeconds) || elapsedSeconds <= 0.0)
            return;

        _viewWindowTime += elapsedSeconds;
        _viewWindowFrames++;
        if (_viewFrameTime == 0.0 || _viewWindowTime >= 0.5)
            Volatile.Write(ref _viewFps, _viewWindowFrames / _viewWindowTime);
        if (_viewWindowTime >= 0.5)
        {
            _viewWindowTime = 0.0;
            _viewWindowFrames = 0;
        }
        Volatile.Write(ref _viewFrameTime, elapsedSeconds);
    }

    public long TotalFrames { get; private set; }

    // seconds
    public double TotalTime { get; private set; }

    // seconds
    public double LastFrameTime { get; private set; }

    public double AverageFrameTime { get; private set; }

    public double CurrentFPS => LastFrameTime > 0 ? 1.0 / LastFrameTime : 0;

    public double AverageFPS => AverageFrameTime > 0 ? 1.0 / AverageFrameTime : 0;

    // bytes
    public long PeakMemoryUsage { get; private set; }

    public long CurrentMemoryUsage => GC.GetTotalMemory(false);

    public int GCCollections => GC.CollectionCount(0);

    internal void BeginFrame()
    {
        _frameTimer.Restart();
    }

    internal void EndFrame(double delta)
    {
        _frameTimer.Stop();
        TotalFrames++;
        TotalTime += delta;
        LastFrameTime = delta;

        _frameTimes.Enqueue(delta);
        while (_frameTimes.Count > FrameTimeHistorySize)
            _frameTimes.Dequeue();

        double sum = 0;
        foreach (var t in _frameTimes) sum += t;
        AverageFrameTime = sum / _frameTimes.Count;

        long currentMem = CurrentMemoryUsage;
        if (currentMem > PeakMemoryUsage)
            PeakMemoryUsage = currentMem;
    }

    public override string ToString()
    {
        return $"FPS: {CurrentFPS:F1} (avg {AverageFPS:F1}), Frames: {TotalFrames}, Memory: {CurrentMemoryUsage / 1024 / 1024}MB";
    }
}

public class Engine : IDisposable
{
    private static Engine _instance = null!;
    private static readonly object _instanceLock = new object();

    private EngineState _state = EngineState.NotInitialized;
    private readonly object _stateLock = new object();
    private bool _hostingLocalHome;
    private int? _localHomePort;
    private World _pendingUserSpaceSetup = null!;
    private readonly Dictionary<string, SubsystemStatus> _subsystemStatus = new Dictionary<string, SubsystemStatus>();
    private Exception _initializationError = null!;

    private readonly Stopwatch _engineTimer = new Stopwatch();
    private readonly EngineMetrics _metrics = new EngineMetrics();
    private double _fixedTimeAccumulator;
    private const double DefaultFixedTimestep = 1.0 / 60.0;

    public WorldManager WorldManager { get; private set; } = null!;
    public WorldLoadingService WorldLoadingService { get; private set; } = null!;
    public FocusManager FocusManager { get; private set; } = null!;
    public Input.InputInterface InputInterface { get; private set; } = null!;
    public AssetManager AssetManager { get; private set; } = null!;
    public GlobalCoroutineManager CoroutineManager { get; private set; } = null!;

    // everything audible mixes through this, the platform sets its device after init
    public Lumora.Core.Audio.AudioSystem AudioSystem { get; private set; } = null!;

    public LumoraClient? CDNClient { get; private set; }
    public ContentCache? ContentCache { get; private set; }

    // friends, requests, blocks and chats of the signed-in account, null until the service is set up
    public Lumora.Core.Social.ISocialService? Social { get; set; }

    private Action<Lumora.Nexus.Cloud.Cdn.RepresentedGroupInfo?>? _representedGroupChanged;
    private Action? _accountIdentityChanged;
    private Action<World>? _worldFocused;
    private Action<string>? _ownProfileChanged;
    private Lumora.Core.Social.ISocialService? _ownProfileSource;
    private int _accountRefresh;

    // any thread can queue here, see RunOnUpdate
    private readonly System.Collections.Concurrent.ConcurrentQueue<Action> _updateWork = new();

    public AccountCard? LocalAccount { get; private set; }

    // for local display only, hosts work out a joiners name from what the joiner proves
    public string LocalUserName => LocalAccount?.Username
        ?? AccountCard.GuestName(Lumora.Core.Security.MachineIdentity.Local.MachineId);

    public LocalDB? LocalDB { get; set; }

    public Networking.Session.SessionAssetTransferer? ActiveSessionTransferer { get; set; }

    public string ResourceRoot { get; set; } = null!;

    // exported files can live only inside the resource pack behind res://, so no disk file is needed
    // paths outside the root give null - xlinka
    public string? TryGetResourcePath(string? diskPath)
    {
        var root = ResourceRoot;
        if (string.IsNullOrEmpty(root) || string.IsNullOrEmpty(diskPath))
            return null;

        static string Norm(string p) => p.Replace('\\', '/').TrimEnd('/');
        var path = Norm(diskPath);
        var prefix = Norm(root);
        if (path.Length <= prefix.Length + 1
            || !path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            || path[prefix.Length] != '/')
            return null;

        var relative = path.Substring(prefix.Length + 1);
        return relative.Length == 0 ? null : "res://" + relative;
    }

    public event Action<EngineState> OnStateChanged = null!;

    public event Action<double> OnPreUpdate = null!;

    public event Action<double> OnPostUpdate = null!;

    public event Action<string, SubsystemStatus> OnSubsystemStatusChanged = null!;

    #region Static Properties

    public static Engine Instance
    {
        get
        {
            if (_instance == null)
                throw new InvalidOperationException("Engine not initialized. Call Engine.InitializeAsync() first.");
            return _instance;
        }
    }

    public static Engine Current => _instance;

    public static bool IsInitialized => _instance?._state == EngineState.Running;

    public static bool HasInstance => _instance != null;

    public static bool ShowDebug { get; set; } = true;

    public static bool IsDedicatedServer { get; set; } = false;

    // a server's content cache can sit outside its data folder, null = the data folder's own - xlinka
    public static string? CacheFolder { get; set; }

    // the server's own identity, what its user in every hosted world is while its host token holds. null off a
    // server - xlinka
    public AccountCard? ServerAccount { get; set; }

    public static string Platform => Environment.OSVersion.Platform.ToString();

    // the platform must identify Android because OSVersion reports Unix for both Android and Linux - xlinka
    public static Lumora.Core.Platform CurrentPlatform { get; set; } = Lumora.Core.Platform.Windows;

    public static bool IsMobilePlatform => CurrentPlatform == Lumora.Core.Platform.Android;

    // phone = a mobile build drawing to its own screen, no headset compositor. set by the platform layer with
    // CurrentPlatform
    public static bool IsHandheld { get; set; }

    // headset Linux is still Linux, Steam, file access and native libs stay available
    public static bool IsSteamFrameStandalone { get; set; }

    public static bool IsStandaloneHeadset => IsMobilePlatform && !IsHandheld || IsSteamFrameStandalone;

    public static bool UseConstrainedResources => IsMobilePlatform || IsStandaloneHeadset;

    // CurrentPlatform stays Windows on purpose, this process really does run against the Win32 API
    public static bool IsWine => WinePlatform.IsWine;

    public static bool IsProton => WinePlatform.IsProton;

    public static string? WineVersion => WinePlatform.Version;

    public static bool IsEditor { get; set; } = false;

    // platform builds still queued for the main thread, textures meshes and skins back from worker threads
    // the settle gate reads it, the platform sets the provider
    public static Func<int>? PlatformWorkPendingProvider { get; set; }

    public static int PlatformWorkPending => PlatformWorkPendingProvider?.Invoke() ?? 0;

    // main-thread flush before hooks so queued renderer work is not attributed to the first hook - xlinka
    public static Func<double>? RendererQueueFlush { get; set; }

    // one allowance a frame, a quarter of the displays, shared by all backlog queues. the constants stay ceilings
    // priority = allowance spent before a queue stops. each queue keeps a floor. non-burst queues skip it except the
    // platforms drain which runs before the window opens at the top of Update and takes what the worlds left -xlinka
    public const double LoadShareActions = 0.4;
    public const double LoadShareHookCreations = 0.5;
    public const double LoadShareStartups = 0.6;
    public const double LoadShareChanges = 0.8;
    public const double LoadShareAll = 1.0;
    private const double LoadAllowanceFraction = 0.25;
    private const double MinLoadAllowanceMs = 2.0;
    private const double MaxLoadAllowanceMs = 6.0;
    private static long _loadAllowanceTicks = LoadTicksFor(60.0);
    private static long _loadSpentTicks;

    private const double MaxLoadScale = 6.0;
    private static double _displayFrameMs = 1000.0 / 60.0;
    private static double _loadScale = 1.0;

    // The runner samples XR on the main thread. Asset workers mustn't query the headset.
    private static volatile bool _paceVrLoads;
    public static bool PaceVrLoads
    {
        get => _paceVrLoads;
        set => _paceVrLoads = value;
    }

    public static double LoadScale => _loadScale;

    public static double DisplayFrameMs => _displayFrameMs;

    public static double LoadAllowanceMs => _loadAllowanceTicks * 1000.0 / Stopwatch.Frequency;

    // headset rate in VR, monitor otherwise. anything that isn't a real rate is ignored
    public static void SetDisplayRefreshRate(double hz)
    {
        if (hz > 1.0 && !double.IsNaN(hz) && !double.IsInfinity(hz))
        {
            Interlocked.Exchange(ref _loadAllowanceTicks, LoadTicksFor(hz));
            _displayFrameMs = 1000.0 / hz;
        }
    }

    private static long LoadTicksFor(double hz)
    {
        double ms = System.Math.Clamp(1000.0 / hz * LoadAllowanceFraction, MinLoadAllowanceMs, MaxLoadAllowanceMs);
        return (long)(ms * Stopwatch.Frequency / 1000.0);
    }

    // true once this frame's shared spend plus the caller's time since startedTicks reaches its share
    public static bool LoadAllowanceSpent(long startedTicks, double share)
        => Interlocked.Read(ref _loadSpentTicks) + (Stopwatch.GetTimestamp() - startedTicks)
           >= (long)(Interlocked.Read(ref _loadAllowanceTicks) * share * _loadScale);

    public static void ChargeLoad(long startedTicks)
        => Interlocked.Add(ref _loadSpentTicks, Stopwatch.GetTimestamp() - startedTicks);

    private static void OpenLoadWindow() => Interlocked.Exchange(ref _loadSpentTicks, 0L);

    #endregion

    #region Instance Properties

    public EngineState State
    {
        get { lock (_stateLock) return _state; }
        private set
        {
            lock (_stateLock)
            {
                if (_state != value)
                {
                    _state = value;
                    OnStateChanged?.Invoke(value);
                }
            }
        }
    }

    public bool IsShuttingDown => State == EngineState.ShuttingDown;

    public bool IsRunning => State == EngineState.Running;

    // seconds
    public double TotalTime => _metrics.TotalTime;

    public long FrameCount => _metrics.TotalFrames;

    public EngineMetrics Metrics => _metrics;

    public double FixedTimestep { get; set; } = DefaultFixedTimestep;

    // caps fixed-step catch-up so a long frame can't spiral
    public int MaxFixedUpdatesPerFrame { get; set; } = 8;

    public bool AutoHostLocalHome { get; set; } = true;

    public bool AutoConnectLocalHome { get; set; } = true;

    public Exception InitializationError => _initializationError;

    public IReadOnlyDictionary<string, SubsystemStatus> SubsystemStatuses => _subsystemStatus;

    #endregion

    #region Initialization

    public Engine()
    {
        lock (_instanceLock)
        {
            if (_instance != null)
                throw new InvalidOperationException("Engine instance already exists. Call Dispose() first.");
            _instance = this;
        }
        // here not in WireNexus, the transports register before init and the QUIC probe reads it. ordering trap -xlinka
        Lumora.Nexus.Security.P256.UseManaged = IsWine;
    }

    // logging and version go in before LumoraNexus starts, it cant reference the engine layer - xlinka
    private static void WireNexus()
    {
        Persistence.LocalEncryption.WireSealedStorage();
        NexusRuntime.AppVersion = EngineVersion.VersionString;
        NexusLog.EnableDebug = LumoraLogger.EnableDebug;
        NexusLog.Sink = (level, message) =>
        {
            switch (level)
            {
                case NexusLogLevel.Warn: LumoraLogger.Warn(message); break;
                case NexusLogLevel.Error: LumoraLogger.Error(message); break;
                case NexusLogLevel.Debug: LumoraLogger.Debug(message); break;
                default: LumoraLogger.Log(message); break;
            }
        };
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (State != EngineState.NotInitialized)
        {
            LumoraLogger.Warn($"Engine already in state {State}, skipping initialization.");
            return;
        }

        State = EngineState.Initializing;
        _engineTimer.Start();
        EngineWarmUp.Start();

        WireNexus();
        Security.Integrity.GameIntegrity.Start();

        LumoraLogger.Log("=====================================");
        LumoraLogger.Log($"Lumora Engine v{EngineVersion.VersionString}");
        LumoraLogger.Log($"Platform: {Platform}");
        LumoraLogger.Log("=====================================");
        LumoraLogger.Log("Engine Initialization Starting");
        LumoraLogger.Log("=====================================");

        try
        {
            LumoraLogger.Log("Initializing core systems...");
            // long collector stops logged with what the collector walked - xlinka
            if (!IsDedicatedServer)
                GcWatch.Start();

            await InitializeSubsystem("FocusManager", async () =>
            {
                FocusManager = new FocusManager();
                await Task.CompletedTask;
            }, cancellationToken);

            await InitializeSubsystem("InputInterface", async () =>
            {
                InputInterface = new Input.InputInterface();
                await InputInterface.InitializeAsync();
            }, cancellationToken);

            await InitializeSubsystem("CoroutineManager", async () =>
            {
                CoroutineManager = new GlobalCoroutineManager();
                await Task.CompletedTask;
            }, cancellationToken);

            LumoraLogger.Log("Initializing asset systems...");

            await InitializeSubsystem("AssetManager", async () =>
            {
                AssetManager = new AssetManager(this);
                await AssetManager.InitializeAsync();
            }, cancellationToken);

            await InitializeSubsystem("ContentCache", async () =>
            {
                var deviceId = Environment.MachineName;
                CDNClient = new LumoraClient(deviceId, "LumoraVR", EngineVersion.VersionString);
                CDNClient.BuildProvider = () => Security.Integrity.BuildIdentity.TryGetHash(out var build) ? build : null;
                // hashed machine identifiers ride along with sign-in once the account service runs device checks
                CDNClient.DeviceEvidenceProvider = Security.DeviceTraits.EvidenceAsync;
                Security.DeviceService.Attach(CDNClient);
                // a rented server's chip says nothing about its owner, it never gets tied to the account - xlinka
                if (!IsDedicatedServer)
                    Security.DeviceAttestation.Attach(CDNClient);
                Security.Integrity.IntegrityGuard.Attach(this);
                // a server signs in as its own identity for its owner, so nothing that follows a person comes along:
                // settings, cloud values, favourites, shares, presence, friends. only the owner's worlds - xlinka
                if (!IsDedicatedServer)
                {
                    AccountSettings.Attach(CDNClient);
                    CloudVariables.Attach(CDNClient);
                    Favourites.Attach(CDNClient);
                    FavouriteAvatar.Attach();
                    FavouriteHome.Attach();
                    FavouriteTrees.Attach(FavouriteKind.Inspector);
                    FavouriteKeyboard.Attach();
                }
                InventorySync.Attach(CDNClient);
                // a server hosting decides who may wear a market item too
                MarketLicences.Attach(CDNClient);
                if (!IsDedicatedServer)
                {
                    ShareInbox.Start();
                    AccountEmail.Attach(CDNClient);
                    Wallet.Attach(CDNClient);
                    OnlinePresence.Attach(CDNClient);
                    // friends, requests, blocks and chats come in with the account through the client. presence goes out
                    // to friends from the focused world -xlinka
                    var platform = OnlinePresence.PlatformName(CurrentPlatform);
                    Social = new Lumora.Core.Social.SocialService(new Lumora.Core.Social.CloudSocialBackend(CDNClient), RunOnUpdate,
                        () => Lumora.Core.Social.PresenceReporter.Build(WorldManager?.FocusedWorld, platform));
                }
                var cachePath = CacheFolder ?? Lumora.Core.Persistence.PathResolver.Resolve("Cache");
                ContentCache = new ContentCache(CDNClient, cachePath);
                AssetCacheBudget.Start();
                CacheSealing.Start();
                await Task.CompletedTask;
            }, cancellationToken);

            AudioSystem = new Lumora.Core.Audio.AudioSystem();


            // physics is initialized per world through World.Physics - xlinka

            LumoraLogger.Log("Initializing world management...");

            await InitializeSubsystem("WorldManager", async () =>
            {
                WorldManager = new WorldManager();
                await WorldManager.InitializeAsync(this);
                WorldLoadingService = new WorldLoadingService(this);
                if (!IsDedicatedServer)
                    WorldBrowsing.WorldVisits.Attach(this);
            }, cancellationToken);

            if (CDNClient != null)
            {
                _representedGroupChanged = OnRepresentedGroupChanged;
                CDNClient.RepresentedGroupChanged += _representedGroupChanged;
                _accountIdentityChanged = OnAccountIdentityChanged;
                CDNClient.AccountIdentityChanged += _accountIdentityChanged;
            }
            if (Social is Lumora.Core.Social.SocialService social && WorldManager != null)
            {
                _worldFocused = _ => social.ReportPresenceSoon();
                WorldManager.WorldFocused += _worldFocused;
            }
            if (Social != null && CDNClient != null)
            {
                _ownProfileSource = Social;
                _ownProfileChanged = OnOwnProfileChanged;
                _ownProfileSource.ProfileChanged += _ownProfileChanged;
            }

            // recording/streaming mark over the local user's name, watched off the frame
            if (!IsDedicatedServer)
                Photos.CaptureWatch.Start(RunOnUpdate);

            LumoraLogger.Log("Post-initialization setup...");
            ProcessStartupArguments();

            State = EngineState.Running;

            var initTime = _engineTimer.Elapsed.TotalSeconds;
            LumoraLogger.Log("=====================================");
            LumoraLogger.Log($"Engine Initialized Successfully in {initTime:F2}s");
            LumoraLogger.Log($"Subsystems: {_subsystemStatus.Count} initialized");
            LumoraLogger.Log("=====================================");
        }
        catch (OperationCanceledException)
        {
            LumoraLogger.Warn("Engine initialization was cancelled.");
            State = EngineState.Failed;
            _initializationError = new OperationCanceledException("Initialization cancelled");
            throw;
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"Engine initialization failed: {ex.Message}");
            LumoraLogger.Error(ex.StackTrace ?? ex.Message);
            State = EngineState.Failed;
            _initializationError = ex;
            lock (_instanceLock) { _instance = null!; }
            throw;
        }
    }

    private async Task InitializeSubsystem(string name, Func<Task> initializer, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        SetSubsystemStatus(name, SubsystemStatus.Initializing);

        try
        {
            var sw = Stopwatch.StartNew();
            await initializer();
            sw.Stop();
            SetSubsystemStatus(name, SubsystemStatus.Ready);
            LumoraLogger.Log($"  [{sw.ElapsedMilliseconds}ms] {name} initialized");
        }
        catch (Exception ex)
        {
            SetSubsystemStatus(name, SubsystemStatus.Failed);
            LumoraLogger.Error($"  [FAILED] {name}: {ex.Message}");
            throw;
        }
    }

    private void SetSubsystemStatus(string name, SubsystemStatus status)
    {
        _subsystemStatus[name] = status;
        OnSubsystemStatusChanged?.Invoke(name, status);
    }

    private void ProcessStartupArguments()
    {
        bool skipLocalHome = false;

        if (!skipLocalHome && AutoHostLocalHome)
        {
            StartLocalHome();

            if (AutoConnectLocalHome)
            {
                SwitchToLocalHome();
            }
        }
    }

    #endregion

    #region Local Home Management

    public static string LocalHomeSavePath => Lumora.Core.Persistence.PathResolver.Resolve("home.lworld");

    private void StartLocalHome()
    {
        if (_hostingLocalHome)
        {
            SwitchToLocalHome();
            return;
        }

        if (_localHomePort is null)
        {
            _localHomePort = SimpleIpHelpers.HostingPortUdp();
        }

        var savePath = LocalHomeSavePath;
        var world = Lumora.Core.Persistence.DurableFile.Exists(savePath)
            ? WorldManager?.StartSessionDeferred(
                "LocalHome", (ushort)_localHomePort.Value, GetHostUserName(), "",
                SessionVisibility.Private, 16,
                () => WorldStorage.ReadTree(savePath),
                (w, tree) => WorldStorage.IntegrateTreeStaged(w, tree, savePath, loaded =>
                {
                    if (loaded)
                    {
                        Templates.LocalHomeWorldTemplate.RemoveRetired(w);
                        Security.ItemSeals.DropForeignOnLoad(w.RootSlot);
                    }
                    else
                    {
                        LumoraLogger.Warn("Engine: LocalHome save failed to load; falling back to template.");
                        WorldTemplates.ApplyTemplate(w, "LocalHome");
                    }
                    // Exit and Save compares against the home as it opened
                    w.MarkContentSavedWhenSettled();
                }))
            : WorldManager?.StartSession("LocalHome", (ushort)_localHomePort.Value, GetHostUserName(), "LocalHome",
                w => w.MarkContentSavedWhenSettled());
        if (world == null)
        {
            LumoraLogger.Error("Engine: Failed to start LocalHome session.");
            return;
        }

        _hostingLocalHome = true;
        LumoraLogger.Log($"Engine: LocalHome hosted on port {_localHomePort.Value}.");

        _pendingUserSpaceSetup = world;
    }

    private void SwitchToLocalHome()
    {
        var world = WorldManager?.GetWorldByName("LocalHome");
        if (world != null)
        {
            WorldManager!.SwitchToWorld(world);
            LumoraLogger.Log("Engine: Switched to LocalHome world.");
        }
        else
        {
            LumoraLogger.Warn("Engine: LocalHome world not found.");
        }
    }

    private string GetHostUserName() => LocalUserName;

    // runs off the cloud client's thread. newer change replaces a waiting one -xlinka
    private void OnAccountIdentityChanged()
    {
        var client = CDNClient;
        if (client == null)
            return;
        int ticket = System.Threading.Interlocked.Increment(ref _accountRefresh);

        // the server is itself in every world it hosts, never its owner, so no account lookup - xlinka
        if (IsDedicatedServer)
        {
            LocalAccount = client.IsAuthenticated ? ServerAccount : null;
            LumoraLogger.Log($"Engine: local identity is now '{LocalUserName}'{(LocalAccount != null ? " (server)" : " (no host token)")}");
            ApplyLocalAccountToWorlds();
            return;
        }

        _ = Task.Run(async () =>
        {
            AccountCard? card = null;
            try
            {
                // our own name only needs the account id, no published key, so worlds we host still name us if key
                // publishing failed
                string? id = null;
                if (client.IsAuthenticated)
                {
                    var resolved = await client.ResolveAccountUserId();
                    id = resolved.Success ? resolved.Data : null;
                }
                if (!string.IsNullOrEmpty(id))
                {
                    // prefetch so the account's own seals check without a round trip
                    Security.SealCloud.Directory?.Prefetch(id);
                    var answer = await client.GetPlatformUserAsync(id);
                    if (answer.Success)
                        card = AccountCard.From(answer.Data);
                }
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"Engine: could not read our own account card ({ex.Message})");
            }
            if (ticket != System.Threading.Volatile.Read(ref _accountRefresh))
                return;

            LocalAccount = card;
            LumoraLogger.Log($"Engine: local identity is now '{LocalUserName}'{(card != null ? " (account)" : " (guest)")}");
            ApplyLocalAccountToWorlds();
        });
    }

    private void ApplyLocalAccountToWorlds()
    {
        var manager = WorldManager;
        if (manager == null)
            return;

        var card = LocalAccount;
        var name = LocalUserName;
        var machineKey = Lumora.Core.Security.MachineIdentity.Local.MachineId;
        var worlds = manager.Worlds;
        for (int i = 0; i < worlds.Count; i++)
        {
            var world = worlds[i];
            if (world == null || world.IsDestroyed)
                continue;
            world.RunSynchronously(() =>
            {
                var user = world.LocalUser;
                if (user == null || user.IsDestroyed)
                    return;
                if (world.IsAuthority)
                {
                    user.ApplyAccount(card, machineKey);
                    if (world.Session?.Metadata is { } metadata)
                        metadata.HostUsername = name;
                }
                else
                {
                    world.Session?.Connections?.SendAccountChange();
                }
            });
        }
    }

    private void OnRepresentedGroupChanged(Lumora.Nexus.Cloud.Cdn.RepresentedGroupInfo? group)
        => OnAccountIdentityChanged();

    // the backend pushes ProfileChanged about us when our supporter tier, name colour, picture or badges move, so
    // nameplates, the Is Supporter node and the account card follow without a restart or a rejoin. a status or bio
    // edit raises the same event, so only a changed look is applied and hosts get no account claim for nothing -xlinka
    private void OnOwnProfileChanged(string userId)
    {
        var client = CDNClient;
        var known = LocalAccount;
        if (client == null || known == null || !string.Equals(userId, known.AccountId, StringComparison.Ordinal))
            return;
        int ticket = System.Threading.Volatile.Read(ref _accountRefresh);

        _ = Task.Run(async () =>
        {
            AccountCard? card = null;
            try
            {
                var answer = await client.GetPlatformUserAsync(known.AccountId);
                if (answer.Success)
                    card = AccountCard.From(answer.Data);
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"Engine: could not reread our own account card ({ex.Message})");
            }
            if (card == null || card.AccountId != known.AccountId
                || ticket != System.Threading.Volatile.Read(ref _accountRefresh) || !ReferenceEquals(known, LocalAccount))
                return;
            if (card.IsSupporter == known.IsSupporter && card.SupporterTier == known.SupporterTier
                && card.SupporterColor.Equals(known.SupporterColor) && card.SupporterStyle == known.SupporterStyle
                && card.NameColor.Equals(known.NameColor) && card.IsStaff == known.IsStaff && card.Titles == known.Titles && card.ProfileStamp == known.ProfileStamp
                && card.NameplateEffect == known.NameplateEffect && card.PictureHash == known.PictureHash && card.PictureMoves == known.PictureMoves)
                return;

            LocalAccount = card;
            LumoraLogger.Log($"Engine: account card moved, supporter {(card.IsSupporter ? "'" + card.SupporterTier + "'" : "none")}");
            ApplyLocalAccountToWorlds();
        });
    }

    public World GetPendingUserSpaceSetup() => _pendingUserSpaceSetup;

    public void ClearPendingUserSpaceSetup() => _pendingUserSpaceSetup = null!;

    public void JoinLocalHome() => SwitchToLocalHome();

    public void JoinServer(string address, int port, string worldName = "RemoteWorld")
    {
        JoinThroughLoader(worldName, new UriBuilder("lnl", address, port).Uri);
    }

    // main thread
    public void JoinThroughLoader(string worldName, Uri uri)
    {
        var loader = WorldLoadingService;
        if (loader == null)
        {
            WorldManager?.JoinSession(worldName, uri);
            return;
        }
        if (loader.JoinSessionAsync(worldName, uri, focusWhenReady: true) == null)
            LumoraLogger.Warn($"Engine: join of {uri} not started, another join is still in progress");
    }

    #endregion

    #region Update Loop

    // the input pass on its own, main thread, before a world frame is handed to the world thread. the drivers read the
    // platform there and the frame then reads what they wrote, Update skips its own pass for that frame
    public void CaptureInput(double delta)
    {
        if (State != EngineState.Running)
            return;
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        InputInterface?.ProcessInput(delta);
        _capturedInputMs = (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        _inputCaptured = true;
    }

    private bool _inputCaptured;
    private double _capturedInputMs;

    public void Update(double delta)
    {
        using var frameStage = MainThreadWatch.Enter("engine update callbacks");
        if (State != EngineState.Running)
            return;

        _metrics.BeginFrame();
        // A missed headset refresh shouldn't give the loader extra work on the next frame.
        _loadScale = PaceVrLoads ? 1.0 : System.Math.Clamp(delta * 1000.0 / _displayFrameMs, 1.0, MaxLoadScale);
        OpenLoadWindow();
        OnPreUpdate?.Invoke(delta);

        try
        {
            // a frame parked on the world thread doesnt count the parking as its own cost
            long _ts = WorldStepper.Clock();
            double _mspt = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            double Lap() { long n = WorldStepper.Clock(); double ms = (n - _ts) * _mspt; _ts = n; return ms; }

            double msInput;
            if (_inputCaptured)
            {
                _inputCaptured = false;
                msInput = _capturedInputMs;
                Lap();
            }
            else
            {
                MainThreadWatch.SetStage("input update");
                InputInterface?.ProcessInput(delta);
                msInput = Lap();
            }

            MainThreadWatch.SetStage("coroutines and queued actions");
            CoroutineManager?.Update((float)delta);
            RunQueuedUpdateWork();
            double msCoroutines = Lap();

            // before the worlds, outputs fold group volumes into their gain while building params so those have to be this frames
            MainThreadWatch.SetStage("audio update");
            AudioSystem?.Update();

            MainThreadWatch.SetStage("worlds and component hooks");
            WorldManager?.Update(delta);
            double msWorlds = Lap();

            MainThreadWatch.SetStage("settings and fixed updates");
            EngineSettings.SaveIfDue();

            ProcessFixedUpdates(delta);
            InputInterface?.SyncTrackingSpaceToFocusedLocalUser();
            double msFixed = Lap();

            MainThreadWatch.SetStage("asset update");
            AssetManager?.Update((float)delta);
            double msAssets = Lap();

            LastEnginePhases = new EnginePhaseProfile(msInput, msCoroutines, msWorlds, msFixed, msAssets);
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"Engine Update error: {ex.Message}");
            if (ShowDebug) LumoraLogger.Error(ex.StackTrace ?? ex.Message);
        }

        MainThreadWatch.SetStage("post-update callbacks and metrics");
        OnPostUpdate?.Invoke(delta);
        GcPacer.EndFrame();
        MemoryWatch.Tick();
        FrameWatch.Tick(this);
        _metrics.EndFrame(delta);
    }

    public readonly struct EnginePhaseProfile
    {
        public readonly double InputMs;
        public readonly double CoroutinesMs;
        public readonly double WorldsMs;
        public readonly double FixedMs;
        public readonly double AssetsMs;

        public EnginePhaseProfile(double input, double coroutines, double worlds, double fixedUpdates, double assets)
        {
            InputMs = input;
            CoroutinesMs = coroutines;
            WorldsMs = worlds;
            FixedMs = fixedUpdates;
            AssetsMs = assets;
        }

        public double TotalMs => InputMs + CoroutinesMs + WorldsMs + FixedMs + AssetsMs;
    }

    public EnginePhaseProfile LastEnginePhases { get; private set; }

    // any thread. runs after coroutines, before world updates. work queued during a pass waits for the next frame.
    // nothing runs while the engine is not running -xlinka
    public void RunOnUpdate(Action action)
    {
        if (action != null)
            _updateWork.Enqueue(action);
    }

    private void RunQueuedUpdateWork()
    {
        for (int count = _updateWork.Count; count > 0 && _updateWork.TryDequeue(out var action); count--)
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                LumoraLogger.Error($"Engine: queued update work failed: {ex}");
            }
        }
    }

    private void ProcessFixedUpdates(double delta)
    {
        _fixedTimeAccumulator += delta;

        int fixedUpdates = 0;
        while (_fixedTimeAccumulator >= FixedTimestep && fixedUpdates < MaxFixedUpdatesPerFrame)
        {
            FixedUpdateInternal(FixedTimestep);
            _fixedTimeAccumulator -= FixedTimestep;
            fixedUpdates++;
        }

        // stop the spiral of death
        if (_fixedTimeAccumulator > FixedTimestep * MaxFixedUpdatesPerFrame)
        {
            _fixedTimeAccumulator = 0;
        }
    }

    private void FixedUpdateInternal(double fixedDelta)
    {
        WorldManager?.FixedUpdate(fixedDelta);
    }

    public void FixedUpdate(double fixedDelta)
    {
        if (State != EngineState.Running)
            return;

        FixedUpdateInternal(fixedDelta);
    }

    public void LateUpdate(double delta)
    {
        using var frameStage = MainThreadWatch.Enter("world late update");
        if (State != EngineState.Running)
            return;

        WorldManager?.LateUpdate(delta);
    }

    #endregion

    #region Shutdown

    public void RequestShutdown()
    {
        if (State != EngineState.Running)
            return;

        LumoraLogger.Log("Engine: Shutdown requested.");
        Dispose();
    }

    // the platform layer closes the app on this, which tears the engine down through the normal exit path
    public event Action? QuitRequested;

    // fires QuitRequested, doesn't dispose inline, so it's safe from UI during a world update
    public void RequestQuit() => QuitRequested?.Invoke();

    public void Dispose()
    {
        if (State == EngineState.Disposed || State == EngineState.NotInitialized)
            return;

        State = EngineState.ShuttingDown;

        LumoraLogger.Log("=====================================");
        LumoraLogger.Log("Engine Shutdown Starting...");
        LumoraLogger.Log("=====================================");

        if (CDNClient != null && _representedGroupChanged != null)
        {
            CDNClient.RepresentedGroupChanged -= _representedGroupChanged;
            _representedGroupChanged = null;
        }
        if (CDNClient != null && _accountIdentityChanged != null)
        {
            CDNClient.AccountIdentityChanged -= _accountIdentityChanged;
            _accountIdentityChanged = null;
        }
        if (WorldManager != null && _worldFocused != null)
        {
            WorldManager.WorldFocused -= _worldFocused;
            _worldFocused = null;
        }
        if (_ownProfileSource != null && _ownProfileChanged != null)
        {
            _ownProfileSource.ProfileChanged -= _ownProfileChanged;
            _ownProfileChanged = null;
            _ownProfileSource = null;
        }

        DisposeSubsystem("CaptureWatch", Photos.CaptureWatch.Stop);

        // every exit path ends here including the window close button, so the last setting reaches disk and the
        // account
        // before the client is gone
        DisposeSubsystem("Settings", () =>
        {
            EngineSettings.Commit();
            AccountSettings.Flush(TimeSpan.FromSeconds(3));
            CloudVariables.Flush(TimeSpan.FromSeconds(3));
        });

        // dispose in reverse init order
        DisposeSubsystem("WorldManager", () => { WorldManager?.Dispose(); WorldManager = null!; });
        DisposeSubsystem("AudioSystem", () => { AudioSystem?.Dispose(); AudioSystem = null!; });
        // social feed and presence reports stop before the client they go through
        DisposeSubsystem("Social", () => { (Social as IDisposable)?.Dispose(); Social = null; });
        // queue stops before its client, anything unsent waits for the next run
        DisposeSubsystem("ShareInbox", ShareInbox.Stop);
        DisposeSubsystem("InventorySync", () => InventorySync.Use(null));
        DisposeSubsystem("OnlinePresence", OnlinePresence.Stop);
        DisposeSubsystem("ContentCache", () => { AssetCacheBudget.Stop(); CacheSealing.Stop(); ContentCache?.Dispose(); ContentCache = null; CDNClient?.Dispose(); CDNClient = null; });
        DisposeSubsystem("AssetManager", () => { AssetManager?.Dispose(); AssetManager = null!; });
        DisposeSubsystem("CoroutineManager", () => { CoroutineManager?.Dispose(); CoroutineManager = null!; });
        DisposeSubsystem("InputInterface", () => { InputInterface?.Dispose(); InputInterface = null!; });
        DisposeSubsystem("FocusManager", () => { FocusManager = null!; });

        _engineTimer.Stop();
        var runTime = _engineTimer.Elapsed.TotalSeconds;

        State = EngineState.Disposed;

        lock (_instanceLock)
        {
            if (_instance == this)
                _instance = null!;
        }

        LumoraLogger.Log("=====================================");
        LumoraLogger.Log($"Engine Shutdown Complete");
        LumoraLogger.Log($"Total runtime: {runTime:F2}s, Frames: {_metrics.TotalFrames}");
        LumoraLogger.Log("=====================================");
    }

    private void DisposeSubsystem(string name, Action disposer)
    {
        try
        {
            var sw = Stopwatch.StartNew();
            disposer();
            sw.Stop();
            SetSubsystemStatus(name, SubsystemStatus.Disposed);
            LumoraLogger.Log($"  [{sw.ElapsedMilliseconds}ms] {name} disposed");
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"  [ERROR] {name} disposal: {ex.Message}");
        }
    }

    #endregion

    #region Utility

    public string GetDiagnostics()
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"Lumora Engine v{EngineVersion.VersionString}");
        sb.AppendLine($"State: {State}");
        sb.AppendLine($"Platform: {Platform}");
        sb.AppendLine($"Runtime: {TotalTime:F2}s");
        sb.AppendLine($"Frames: {FrameCount}");
        sb.AppendLine($"FPS: {_metrics.CurrentFPS:F1} (avg {_metrics.AverageFPS:F1})");
        sb.AppendLine($"Memory: {_metrics.CurrentMemoryUsage / 1024 / 1024}MB (peak {_metrics.PeakMemoryUsage / 1024 / 1024}MB)");
        sb.AppendLine($"GC Collections: {_metrics.GCCollections}");
        sb.AppendLine("Subsystems:");
        foreach (var kvp in _subsystemStatus)
            sb.AppendLine($"  {kvp.Key}: {kvp.Value}");
        if (WorldManager != null)
            sb.AppendLine($"Worlds: {WorldManager.WorldCount}");
        return sb.ToString();
    }

    #endregion
}
