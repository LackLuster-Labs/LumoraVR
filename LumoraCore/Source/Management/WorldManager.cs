// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Lumora.Core;
using Lumora.Core.Helpers;
using Lumora.Core.Localization;
using Lumora.Core.Networking.Session;
using Lumora.Core.Templates;
using Lumora.Nexus.Cloud;
using World = Lumora.Core.World;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Management;

public class WorldManager : IDisposable
{
    private readonly List<World> _worlds = new();
    private readonly List<World> _destroyWorlds = new();
    private readonly List<World> _privateOverlayWorlds = new();
    private readonly object _worldsLock = new object();

    // per-pass snapshots of _worlds, one buffer per pass
    // passes are separate calls on the main loop thread, Update, fixed steps, then LateUpdate, and never nest so each
    // owns its buffer -xlinka
    private readonly List<World> _updateScratch = new();
    private readonly List<World> _fixedUpdateScratch = new();
    private readonly List<World> _lateUpdateScratch = new();
    private readonly List<World> _pendingStartScratch = new();

    private World _focusedWorld = null!;
    private World _userspaceWorld = null!;
    private World _setWorldFocus = null!;
    private bool _initialized = false;
    private Engine _engine = null!;

    // set once shutdown starts. a world asked for after that, like a favourite home whose fetch lands mid quit, finds
    // the transports already stopped and would join the list being disposed - xlinka
    private volatile bool _closing;

    public bool IsClosing => _closing || _engine?.State is EngineState.ShuttingDown or EngineState.Disposed;

    private bool RefusedWhileClosing(string what)
    {
        if (!IsClosing)
            return false;
        LumoraLogger.Log($"WorldManager: not opening '{what}', the game is shutting down");
        return true;
    }

    private const double BackgroundWorldTickHz = 10.0;
    // a tick costing more than the gap between ticks runs every frame so an unseen world sets the frame rate
    // the gap grows with the ticks cost, a world out of sight takes a fifth of the time at most -xlinka
    private const double BackgroundTickGapPerCost = 5.0;
    private readonly Dictionary<World, double> _backgroundUpdateAccum = new();

    // throttle only once another world holds focus, worlds start as Background, throttling the boot window starves
    // the rig and Root spawn. userspace never throttled. a world settling into focus runs full rate -xlinka
    private bool IsThrottledBackgroundWorld(World world)
        => !Engine.IsDedicatedServer
           && world.Focus == World.WorldFocus.Background
           && _focusedWorld != null && !_focusedWorld.IsDestroyed
           && !ReferenceEquals(world, _focusedWorld)
           && !ReferenceEquals(world, _userspaceWorld)
           && !ReferenceEquals(world, _setWorldFocus);

    // a world still settling after this long goes in view anyway, platform work from other worlds or something that
    // uploads every frame can keep it settling for good. a joiner's screen share picture waits on the same cap
    internal const double SettleTimeoutSeconds = 15.0;
    private readonly HashSet<World> _settledWorlds = new();
    private World _settlingWorld = null!;
    private double _settlingFor;

    public IWorldManagerHook Hook { get; set; } = null!;

    public event Action<World> WorldAdded = null!;
    public event Action<World> WorldRemoved = null!;
    public event Action<World> WorldFocused = null!;

    public World FocusedWorld => _focusedWorld;

    public World PendingFocusWorld => _setWorldFocus;

    public World SettlingWorld => _settlingWorld;

    public World LoadingWorld
    {
        get
        {
            var queued = _setWorldFocus;
            if (queued != null && !queued.IsDestroyed && (queued.IsLoading || ReferenceEquals(queued, _settlingWorld)))
                return queued;
            var focused = _focusedWorld;
            if (focused != null && !focused.IsDestroyed && focused.IsLoading)
                return focused;
            return null!;
        }
    }

    public World UserspaceWorld
    {
        get => _userspaceWorld;
        set
        {
            if (value != null && !ComponentExecutionPolicy.IsUserspace(value))
                throw new InvalidOperationException("Only engine-created private userspace can own personal controls.");
            _userspaceWorld = value!;
            if (_userspaceWorld != null)
            {
                PrivateOverlayWorld(_userspaceWorld);
                Components.WorldLoadIndicator.Attach(_userspaceWorld);
            }
        }
    }

    public int WorldCount
    {
        get
        {
            lock (_worldsLock)
            {
                return _worlds.Count;
            }
        }
    }

    // any world still loading, focused or not
    public bool AnyWorldLoading()
    {
        lock (_worldsLock)
        {
            for (int i = 0; i < _worlds.Count; i++)
            {
                var world = _worlds[i];
                if (!world.IsDestroyed && world.IsLoading)
                    return true;
            }
        }
        return false;
    }

    // a world this machine hosts with someone else in it, a stall here stalls them too
    public bool HostsOthers()
    {
        lock (_worldsLock)
        {
            for (int i = 0; i < _worlds.Count; i++)
            {
                var world = _worlds[i];
                if (!world.IsDestroyed && world.IsAuthority && world.UserCount > 1)
                    return true;
            }
        }
        return false;
    }

    public IReadOnlyList<World> Worlds
    {
        get
        {
            lock (_worldsLock)
            {
                return _worlds.AsReadOnly();
            }
        }
    }

    public async Task InitializeAsync(Engine engine)
    {
        if (_initialized)
        {
            LumoraLogger.Warn("WorldManager already initialized.");
            return;
        }

        _engine = engine;

        await Task.CompletedTask;

        _initialized = true;
        LumoraLogger.Log("WorldManager initialized.");
    }

    public World StartLocal(string name, string templateName = "", Action<World> init = null!)
    {
        if (RefusedWhileClosing(name))
            return null!;
        try
        {
            LumoraLogger.Log($"WorldManager: Starting local world '{name}' with template '{templateName}'");

            var world = World.LocalWorld(_engine, name, (w) =>
            {
                WorldTemplates.ApplyTemplate(w, templateName);
                init?.Invoke(w);
            });

            AddWorld(world);

            LumoraLogger.Log($"WorldManager: Local world '{name}' started successfully");
            return world;
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"WorldManager: Failed to start local world '{name}': {ex}");
            return null!;
        }
    }

    public World StartSession(string name, ushort port, string hostUserName = null!, string templateName = "", Action<World> init = null!)
    {
        return StartSession(name, port, hostUserName, templateName, SessionVisibility.Private, 16, init);
    }

    public World StartSession(
        string name,
        ushort port,
        string hostUserName,
        string templateName,
        SessionVisibility visibility,
        int maxUsers,
        Action<World> init = null!,
        WorldMode mode = WorldMode.Builder,
        GroupHosting? group = null)
    {
        if (RefusedWhileClosing(name))
            return null!;
        try
        {
            LumoraLogger.Log($"WorldManager: Starting session '{name}' on port {port} with template '{templateName}', visibility {visibility}, max {maxUsers}, mode {mode}");

            var world = World.StartSession(_engine, name, port, hostUserName, visibility, maxUsers,
                w => ApplySessionSetup(w, templateName, init, mode, group));

            AddWorld(world);

            LumoraLogger.Log($"WorldManager: Session '{name}' started successfully on port {port}");
            return world;
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"WorldManager: Failed to start session '{name}': {ex}");
            return null!;
        }
    }

    public World StartSessionDeferred<T>(
        string name,
        ushort port,
        string hostUserName,
        string templateName,
        SessionVisibility visibility,
        int maxUsers,
        Func<T> prepare,
        Action<World, T> integrate,
        WorldMode mode = WorldMode.Builder)
    {
        if (RefusedWhileClosing(name))
            return null!;
        try
        {
            LumoraLogger.Log($"WorldManager: Starting session '{name}' on port {port} with template '{templateName}', visibility {visibility}, max {maxUsers}, mode {mode}");

            var world = World.StartSessionDeferred(_engine, name, port, hostUserName, visibility, maxUsers, prepare,
                (w, payload) => ApplySessionSetup(w, templateName, w2 => integrate(w2, payload), mode, null));

            AddWorld(world);

            LumoraLogger.Log($"WorldManager: Session '{name}' created on port {port}, waiting on its content");
            return world;
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"WorldManager: Failed to start session '{name}': {ex}");
            return null!;
        }
    }

    // template, caller init, mode stamp, in that order for both start paths
    // before the host user exists and before the world runs
    private static void ApplySessionSetup(World w, string templateName, Action<World>? init, WorldMode mode,
        GroupHosting? group)
    {
        WorldTemplates.ApplyTemplate(w, templateName);
        FinishSessionSetup(w, init, mode, group);
    }

    // setup after the template, shared by the one-call and staged builds
    private static void FinishSessionSetup(World w, Action<World>? init, WorldMode mode, GroupHosting? group,
        World.WorldAccessLevel? access = null, bool mature = false)
    {
        init?.Invoke(w);
        if (mature)
            MarkMature(w);
        // loaded worlds keep the saved mode. set before StartRunning so the permission preset applies
        // template-attached settings are still defaults and take the host's pick, else a Social or Event host is Builder -xlinka
        var settings = w.RootSlot?.GetComponent<WorldSettings>();
        if (settings == null || settings.SeededByEngine)
            w.Mode = mode;
        // the start line names the mode asked for, a save that keeps its own reads like a Builder start otherwise
        else if (w.Mode != mode)
            LumoraLogger.Log($"WorldManager: '{w.WorldName.Value}' keeps its saved mode {w.Mode}, not the {mode} it was started with");
        // mode tag in the session listing, the browser shows it
        WorldModePermissions.StampModeTag(w.Session?.Metadata?.Tags, w.Mode);
        if (group == null && access.HasValue)
            SeedAccessLevel(w, access.Value);
        ApplyGroupHosting(w, group);
    }

    // before the world runs so no one reaches the door ahead of the flag, listing and beacon follow at once
    private static void MarkMature(World w)
    {
        var config = w?.Configuration;
        if (w == null || config == null)
            return;
        using (w.EnterConfigEdit())
            config.Mature.Value = true;
        w.Session?.RefreshWorldClaim();
    }

    private static void SeedAccessLevel(World w, World.WorldAccessLevel level)
    {
        var config = w?.Configuration;
        if (w == null || config == null)
            return;

        var visibility = WorldSettings.ToVisibility(level);
        using (w.EnterConfigEdit())
        {
            config.AccessLevel.Value = level;
            config.IsPublic.Value = visibility == SessionVisibility.Public;
        }
        if (w.Session?.Metadata is { } metadata && metadata.Visibility != visibility)
            w.Session.SetVisibility(visibility);
    }

    // AccessLevel written pre-running, its live handler re-advertises, which would fight the visibility mid-create
    // session starts Public whatever the tier, members find a members-only world first, the door refuses the rest -xlinka
    private static void ApplyGroupHosting(World w, GroupHosting? group)
    {
        if (w == null || group == null || string.IsNullOrWhiteSpace(group.GroupId))
            return;

        var config = w.Configuration;
        if (config == null)
            return;

        // engine path, seeds the config inside the world's edit scope -xlinka
        using (w.EnterConfigEdit())
        {
            config.HostGroupId.Value = group.GroupId;
            config.AccessLevel.Value = group.MembersOnly
                ? World.WorldAccessLevel.GroupMembers
                : World.WorldAccessLevel.GroupPublic;
        }
        GroupSessionTags.Stamp(w.Session?.Metadata?.Tags, group.GroupId, group.GroupTag);
        GroupSessionTags.StampAccess(w.Session?.Metadata?.Tags, group.GroupId, config.AccessLevel.Value);

        var root = w.RootSlot;
        if (root != null && root.GetComponent<Components.GroupHostRoster>() == null)
            root.AttachComponent<Components.GroupHostRoster>();
    }

    private static string LocalHostName => Engine.Current?.LocalUserName ?? Environment.MachineName;

    public World HostNewWorld(string templateName, string worldName, World.WorldAccessLevel access, int maxUsers,
        WorldMode mode = WorldMode.Builder, GroupHosting? group = null, bool focus = true, bool mature = false, ushort? port = null)
    {
        ushort chosenPort = port ?? SimpleIpHelpers.HostingPortUdp();
        access = SettingsCatalog.DefaultJoinLevel.Clamp(access);
        var announced = group != null ? SessionVisibility.Public : WorldSettings.ToVisibility(access);
        var world = StartTemplateSession(worldName, chosenPort, LocalHostName, templateName, announced, System.Math.Max(1, maxUsers), mode, group, access, mature);
        if (world != null && focus)
            SwitchToWorld(world);
        return world!;
    }

    // template builds into the held world a few steps a frame like a saved world so hosting never freezes a frame
    // mode and group setup land after the last step, still before the world runs -xlinka
    private World StartTemplateSession(string name, ushort port, string hostUserName, string templateName,
        SessionVisibility visibility, int maxUsers, WorldMode mode, GroupHosting? group, World.WorldAccessLevel access, bool mature)
    {
        if (RefusedWhileClosing(name))
            return null!;
        try
        {
            LumoraLogger.Log($"WorldManager: Starting session '{name}' on port {port} with template '{templateName}', visibility {visibility}, max {maxUsers}, mode {mode}{(mature ? ", 18+" : string.Empty)}");

            var world = World.StartSessionDeferred(_engine, name, port, hostUserName, visibility, maxUsers, () => true,
                (w, _) => WorldTemplates.ApplyTemplateStaged(w, templateName, () => FinishSessionSetup(w, null, mode, group, access, mature)));

            AddWorld(world);

            LumoraLogger.Log($"WorldManager: Session '{name}' created on port {port}, building its content");
            return world;
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"WorldManager: Failed to start session '{name}': {ex}");
            return null!;
        }
    }

    // mature = host it 18+, held in LoadsAsMature since the pick only reaches WorldSettings after the load
    public World OpenSavedWorld(string path, string worldName = null!, bool fromCloudRecord = false,
        World.WorldAccessLevel? access = null, Action<World>? loaded = null, bool focus = true, ushort? fixedPort = null, bool mature = false)
    {
        if (string.IsNullOrEmpty(path) || !System.IO.File.Exists(path))
            return null!;

        var name = string.IsNullOrEmpty(worldName) ? System.IO.Path.GetFileNameWithoutExtension(path) : worldName;
        var level = SettingsCatalog.DefaultJoinLevel.Clamp(access ?? EngineSettings.DefaultJoinLevel);
        ushort port = fixedPort ?? SimpleIpHelpers.HostingPortUdp();
        // read + decompress + parse on a task, integrate on the world thread once it lands
        var world = StartSessionDeferred(name, port, LocalHostName, "", SessionVisibility.Private,
            16,
            () => Persistence.WorldStorage.ReadTree(path),
            (w, tree) =>
            {
                w.LoadsAsMature = mature;
                Persistence.WorldStorage.IntegrateTreeStaged(w, tree, path, ok =>
                {
                    if (ok && !fromCloudRecord)
                        Security.ItemSeals.DropForeignOnLoad(w.RootSlot);
                    if (string.IsNullOrEmpty(w.Configuration?.HostGroupId.Value))
                        SeedAccessLevel(w, level);
                    else
                        SavedGroupHosting.Resume(w, level);
                    if (ok)
                        loaded?.Invoke(w);
                    // copies a saved 18+ switch into the session metadata
                    w.Session?.RefreshWorldClaim();
                    w.LoadsAsMature = false;
                });
            });
        if (world != null && focus)
            SwitchToWorld(world);
        return world!;
    }

    public World JoinSession(string name, string address, ushort port)
    {
        // plain host+port means LNL, the only scheme addressed this way
        return JoinSession(name, new UriBuilder("lnl", address, port).Uri);
    }

    public World JoinSession(string name, Uri uri)
    {
        if (RefusedWhileClosing(name))
            return null!;
        if (AccountEmail.JoinsHeld)
        {
            LumoraLogger.Warn($"WorldManager: not joining {uri}, the account's email is not verified");
            return null!;
        }
        try
        {
            LumoraLogger.Log($"WorldManager: Joining session {uri}");
            var world = World.JoinSession(_engine, name, uri);
            AddWorld(world);
            LumoraLogger.Log($"WorldManager: Successfully joined session {uri}");
            return world;
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"WorldManager: Failed to join session {uri}: {ex.Message}");
            return null!;
        }
    }

    public async Task<World> JoinSessionAsync(string name, string address, ushort port)
    {
        if (RefusedWhileClosing(name))
            return null!;
        if (await EmailJoinGate.HoldsAsync())
        {
            LumoraLogger.Warn($"WorldManager: not joining {address}:{port}, the account's email is not verified");
            return null!;
        }
        try
        {
            LumoraLogger.Log($"WorldManager: Joining session at {address}:{port}");

            var uri = new UriBuilder("lnl", address, port).Uri;
            var world = await World.JoinSessionAsync(_engine, name, uri);
            if (world == null)
            {
                LumoraLogger.Error($"WorldManager: Failed to join session at {address}:{port}");
                return null!;
            }

            AddWorld(world);
            LumoraLogger.Log($"WorldManager: Successfully joined session at {address}:{port}");
            return world;
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"WorldManager: Failed to join session at {address}:{port}: {ex.Message}");
            return null!;
        }
    }

    public void AddWorld(World world)
    {
        if (world == null)
            return;

        // made on another thread before shutdown began and handed in after, nothing would dispose it - xlinka
        if (_closing)
        {
            try { world.Dispose(); }
            catch (Exception ex) { LumoraLogger.Error($"WorldManager: Error disposing a world that arrived during shutdown: {ex.Message}"); }
            return;
        }

        world.WorldManager = this;

        if (world.Session != null)
        {
            world.Session.OnDisconnected += () => OnWorldDisconnected(world);
        }

        lock (_worldsLock)
        {
            if (!_worlds.Contains(world))
            {
                _worlds.Add(world);
            }
        }

        GcPacer.WorldArriving();

        try
        {
            WorldAdded?.Invoke(world);
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"WorldManager: Error in WorldAdded event: {ex.Message}");
        }
    }

    // leave like a lost connection, focus goes home first then the world closes
    public void LeaveWorld(World world)
    {
        if (world == null || world.IsDestroyed || IsLocalHome(world))
            return;
        OnWorldDisconnected(world);
    }

    private void OnWorldDisconnected(World disconnectedWorld)
    {
        LumoraLogger.Log($"WorldManager: World '{disconnectedWorld.WorldName.Value}' disconnected");

        if (_focusedWorld == disconnectedWorld)
        {
            LumoraLogger.Debug("WorldManager: Disconnected world was focused, switching to fallback");

            World fallbackWorld = null!;
            lock (_worldsLock)
            {
                fallbackWorld = _worlds.Find(w => !w.IsDestroyed && 
                                                  w.State == World.WorldState.Running && 
                                                  w.WorldName.Value == "LocalHome")!;

                if (fallbackWorld == null)
                {
                    fallbackWorld = _worlds.Find(w => !w.IsDestroyed && 
                                                      w.State == World.WorldState.Running &&
                                                      w != disconnectedWorld)!;
                }
            }

            if (fallbackWorld != null)
            {
                LumoraLogger.Debug($"WorldManager: Switching focus to fallback world '{fallbackWorld.WorldName.Value}'");
                FocusWorld(fallbackWorld);
            }
            else
            {
                LumoraLogger.Warn("WorldManager: No fallback world available after disconnect");
                _focusedWorld = null!;
            }
        }

        DestroyWorld(disconnectedWorld);
    }

    // home is where every closed world sends you and what userspace was set up against, so it stays open all run
    // shutdown disposes it directly, never through here -xlinka
    public static bool IsLocalHome(World? world)
        => world != null && world.WorldName?.Value == "LocalHome";

    public static bool IsLocalHomeName(string? name) => name == "LocalHome";

    // display text only, lookups and the saved home still go by WorldName "LocalHome" -xlinka
    public static readonly LocaleText LocalHomeTitle = "World.Local".AsLocale("Local");

    public static string DisplayName(World? world)
    {
        if (world == null)
            return string.Empty;
        if (IsLocalHome(world))
            return LocalHomeTitle.Resolve();
        string? name = world.WorldName?.Value;
        return string.IsNullOrEmpty(name) ? world.Name : name;
    }

    public void DestroyWorld(World world)
    {
        if (world == null)
            return;
        if (IsLocalHome(world) && !world.IsDisposed)
        {
            LumoraLogger.Warn("WorldManager: The local home cannot be closed");
            return;
        }

        lock (_destroyWorlds)
        {
            if (!_destroyWorlds.Contains(world))
            {
                _destroyWorlds.Add(world);
                LumoraLogger.Debug($"WorldManager: Queued world '{world.WorldName.Value}' for destruction");
            }
        }
    }

    public void FocusWorld(World world)
    {
        if (world == null)
        {
            LumoraLogger.Warn("WorldManager: Cannot focus null world");
            return;
        }

        if (world.IsDestroyed)
        {
            LumoraLogger.Warn($"WorldManager: '{world.WorldName.Value}' is destroyed already, focus stays where it is");
            return;
        }

        // queued, the update loop applies it
        _setWorldFocus = world;
    }

    public World GetWorldByName(string name)
    {
        lock (_worldsLock)
        {
            return _worlds.Find(w => w.WorldName.Value == name)!;
        }
    }

    // local user only, always on top
    public void PrivateOverlayWorld(World world)
    {
        if (world == null) return;

        world.Focus = World.WorldFocus.PrivateOverlay;

        if (!_privateOverlayWorlds.Contains(world))
        {
            _privateOverlayWorlds.Add(world);
        }

        // managed worlds get a WorldHook
        AddWorld(world);

        LumoraLogger.Debug($"WorldManager: Set world '{world.WorldName.Value}' as private overlay");
    }

    public void SwitchToWorld(World world)
    {
        FocusWorld(world);
    }

    private void RemoveWorld(World world)
    {
        lock (_worldsLock)
        {
            _worlds.Remove(world);
        }
        _backgroundUpdateAccum.Remove(world); // don't keep a dead world alive via the throttle accumulator
        _settledWorlds.Remove(world);
        if (ReferenceEquals(_settlingWorld, world))
            _settlingWorld = null!;

        try
        {
            WorldRemoved?.Invoke(world);
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"WorldManager: Error in WorldRemoved event: {ex.Message}");
        }
    }

    public void Update(double delta)
    {
        if (!_initialized)
            return;

        // before the focus change, a world whose content just landed finishes starting here
        // so the focus request queued at creation lands on a running world the same frame
        PumpPendingSessionStarts();

        ProcessFocusChange(delta);

        ProcessDestructions();

        UpdateWorlds(delta);
    }

    private void PumpPendingSessionStarts()
    {
        var pending = _pendingStartScratch;
        pending.Clear();
        lock (_worldsLock)
        {
            for (int i = 0; i < _worlds.Count; i++)
            {
                if (_worlds[i].IsSessionStartPending)
                    pending.Add(_worlds[i]);
            }
        }

        for (int i = 0; i < pending.Count; i++)
        {
            WorldStepper.Yield();
            pending[i].TickPendingSessionStart();
        }

        pending.Clear();
    }

    public void FixedUpdate(double fixedDelta)
    {
        if (!_initialized)
            return;

        FixedUpdateWorlds(fixedDelta);
    }

    public void LateUpdate(double delta)
    {
        if (!_initialized)
            return;

        LateUpdateWorlds(delta);
    }

    // drops the held focus request if it's for this world, for cancelled joins
    public void CancelFocus(World world)
    {
        if (world != null && ReferenceEquals(_setWorldFocus, world))
            _setWorldFocus = null!;
        if (world != null && ReferenceEquals(_settlingWorld, world))
            _settlingWorld = null!;
    }

    private void ProcessFocusChange(double delta)
    {
        World targetWorld = _setWorldFocus;
        _setWorldFocus = null!;

        if (_focusedWorld != null && _focusedWorld.IsDestroyed && targetWorld == null)
        {
            lock (_worldsLock)
            {
                targetWorld = _worlds.Find(w => !w.IsDestroyed && w.State == World.WorldState.Running)!;
            }
        }

        // a world still prepared off-thread has no host user yet, hold the request until it finishes starting -xlinka
        if (targetWorld != null && targetWorld.IsSessionStartPending)
        {
            _setWorldFocus = targetWorld;
            return;
        }

        if (targetWorld != null && targetWorld != _focusedWorld && HoldForSettle(targetWorld, delta))
        {
            _setWorldFocus = targetWorld;
            return;
        }
        if (!ReferenceEquals(targetWorld, _settlingWorld))
            _settlingWorld = null!;

        if (targetWorld != null && targetWorld != _focusedWorld)
        {
            if (_focusedWorld != null && !_focusedWorld.IsDestroyed)
            {
                _focusedWorld.Focus = World.WorldFocus.Background;
                if (_focusedWorld.LocalUser != null)
                {
                    var user = _focusedWorld.LocalUser;
                    _focusedWorld.RunSynchronously(() =>
                    {
                        user.IsPresent.Value = false;
                        // background worlds tick less often, cancel a pending locomotion gesture now even if focus
                        // comes back before the next background update
                        user.Root?.Slot?.GetComponent<Components.LocomotionController>()?.SuspendInput();
                    });
                }
                LumoraLogger.Debug($"WorldManager: Unfocused world '{_focusedWorld.WorldName.Value}'");
            }

            _focusedWorld = targetWorld;
            _focusedWorld.Focus = World.WorldFocus.Focused;
            // input pass synced tracking to the world focused then, without this positioners place head and hands
            // through the old worlds root for a frame and the capsule follows -xlinka
            _engine?.InputInterface?.SyncTrackingSpaceToFocusedLocalUser();
            if (_focusedWorld.LocalUser != null)
            {
                var user = _focusedWorld.LocalUser;
                _focusedWorld.RunSynchronously(() =>
                {
                    user.IsPresent.Value = true;
                });
            }

            if (_engine?.FocusManager != null)
            {
                _engine.FocusManager.SwitchToWorld(_focusedWorld);
            }

            try
            {
                WorldFocused?.Invoke(_focusedWorld);
            }
            catch (Exception ex)
            {
                LumoraLogger.Error($"WorldManager: Error in WorldFocused event: {ex.Message}");
            }

            LumoraLogger.Debug($"WorldManager: Focused world '{_focusedWorld.WorldName.Value}'");
        }
    }

    private bool HoldForSettle(World world, double delta)
    {
        if (_settledWorlds.Contains(world))
            return false;

        if (!ReferenceEquals(_settlingWorld, world))
        {
            _settlingWorld = world;
            _settlingFor = 0.0;
        }
        else
        {
            _settlingFor += delta;
        }

        bool canWait = world.State == World.WorldState.Running && !world.IsDestroyed
                       && _focusedWorld != null && !_focusedWorld.IsDestroyed;
        bool settling = canWait && world.IsSettling;
        if (settling && _settlingFor < SettleTimeoutSeconds)
            return true;

        if (settling)
            LumoraLogger.Warn($"WorldManager: '{world.WorldName.Value}' still settling after {SettleTimeoutSeconds:0} s ({world.DescribeSettle()}), focusing it anyway");
        else if (_settlingFor > 0.0)
            LumoraLogger.Log($"WorldManager: '{world.WorldName.Value}' settled in {_settlingFor:0.00} s");

        _settledWorlds.Add(world);
        _settlingWorld = null!;
        return false;
    }

    private void ProcessDestructions()
    {
        // disposing runs under the list lock, a park in there would hold it against main
        using var hold = WorldStepper.HoldPark();
        lock (_destroyWorlds)
        {
            if (_destroyWorlds.Count == 0)
                return;

            foreach (var world in _destroyWorlds)
            {
                if (world.IsDisposed)
                    continue;

                try
                {
                    world.Dispose();

                    if (_focusedWorld == world)
                    {
                        _focusedWorld = null!;
                    }

                    RemoveWorld(world);

                    LumoraLogger.Log($"WorldManager: Destroyed world '{world.WorldName.Value}'");
                }
                catch (Exception ex)
                {
                    LumoraLogger.Error($"WorldManager: Error disposing world: {ex.Message}");
                }
            }

            _destroyWorlds.Clear();
        }

        lock (_worldsLock)
        {
            _worlds.RemoveAll(w => w.IsDestroyed);
        }
    }

    private void UpdateWorlds(double delta)
    {
        var runningWorlds = _updateScratch;
        CollectRunningWorlds(runningWorlds);

        // background worlds tick at BackgroundWorldTickHz, accumulate real time, one catch-up update when the
        // interval elapses
        // focused/overlay worlds update every frame
        double interval = BackgroundWorldTickHz > 0 ? 1.0 / BackgroundWorldTickHz : 0.0;
        for (int i = 0; i < runningWorlds.Count; i++)
        {
            WorldStepper.Yield();
            var world = runningWorlds[i];
            try
            {
                if (IsThrottledBackgroundWorld(world))
                {
                    if (interval <= 0.0)
                        continue; // throttle disabled -> background worlds fully paused
                    double acc = (_backgroundUpdateAccum.TryGetValue(world, out var a) ? a : 0.0) + delta;
                    double gap = System.Math.Max(interval, world.LastFrameProfile.TotalMs * BackgroundTickGapPerCost / 1000.0);
                    if (acc < gap)
                    {
                        _backgroundUpdateAccum[world] = acc;
                        continue;
                    }
                    _backgroundUpdateAccum[world] = 0.0;
                    world.LateUpdateFollows = false;
                    world.Update(acc); // accumulated time, keeps the world clock right
                }
                else
                {
                    _backgroundUpdateAccum.Remove(world); // just focused/overlaid, drop any stale accumulator
                    world.LateUpdateFollows = true;
                    world.Update(delta);
                }
            }
            catch (Exception ex)
            {
                LumoraLogger.Error($"WorldManager: Error updating world '{world.WorldName.Value}': {ex}");
            }
        }
    }

    // userspace always first. the dash, its rig and panels read the session world a frame back, but the local home is
    // made before userspace so it would update ahead, the rig's tracked nodes then read the home's tracking space after
    // this frame's walk or turn with the rig still where it was and the dash beam leaves a frame off the hand -xlinka
    private void CollectRunningWorlds(List<World> output)
    {
        output.Clear();
        lock (_worldsLock)
        {
            for (int i = 0; i < _worlds.Count; i++)
            {
                var world = _worlds[i];
                if (world.State == World.WorldState.Running && !world.IsDestroyed)
                {
                    if (ReferenceEquals(world, _userspaceWorld))
                        output.Insert(0, world);
                    else
                        output.Add(world);
                }
            }
        }
    }

    private void FixedUpdateWorlds(double fixedDelta)
    {
        var runningWorlds = _fixedUpdateScratch;
        CollectRunningWorlds(runningWorlds);

        for (int i = 0; i < runningWorlds.Count; i++)
        {
            var world = runningWorlds[i];
            try
            {
                if (IsThrottledBackgroundWorld(world))
                    continue;
                world.FixedUpdate(fixedDelta);
            }
            catch (Exception ex)
            {
                LumoraLogger.Error($"WorldManager: Error in fixed update for world '{world.WorldName.Value}': {ex.Message}");
            }
        }
    }

    private void LateUpdateWorlds(double delta)
    {
        var runningWorlds = _lateUpdateScratch;
        CollectRunningWorlds(runningWorlds);

        for (int i = 0; i < runningWorlds.Count; i++)
        {
            WorldStepper.Yield();
            var world = runningWorlds[i];
            try
            {
                if (IsThrottledBackgroundWorld(world))
                    continue;
                world.LateUpdate(delta);
            }
            catch (Exception ex)
            {
                LumoraLogger.Error($"WorldManager: Error in late update for world '{world.WorldName.Value}': {ex.Message}");
            }
        }
    }

    public void Dispose()
    {
        LumoraLogger.Log("WorldManager: Disposing...");
        _closing = true;
        using var hold = WorldStepper.HoldPark();

        // a world's dispose runs its queued actions and one of those could still add a world, so the list is copied
        // first and walked again till nothing new came in - xlinka
        for (int pass = 0; pass < 4; pass++)
        {
            World[] worlds;
            lock (_worldsLock)
            {
                worlds = _worlds.ToArray();
                _worlds.Clear();
            }
            if (worlds.Length == 0)
                break;
            foreach (var world in worlds)
            {
                if (world == null || world.IsDisposed)
                    continue;
                try
                {
                    world.Dispose();
                }
                catch (Exception ex)
                {
                    LumoraLogger.Error($"WorldManager: Error disposing world: {ex.Message}");
                }
            }
        }

        lock (_destroyWorlds)
        {
            _destroyWorlds.Clear();
        }

        _focusedWorld = null!;
        _initialized = false;
    }
}
