// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core;
using Lumora.Core.Components;
using Lumora.Core.Math;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Fluids;

// dropped in World.WhenDestroyed, main under Safe, or FramePreDraw bloody leaks until a minimized window comes back
// TakeCommands hands out commands once, one ring reader -xlinka
public sealed class FluidSpace
{
    public const string SlotName = "Fluids (local)";
    public const int MaxSystems = FluidLayout.SummarySystemsCapacity;
    public const double SensorInterval = 0.25;
    public const double ContainerWriteInterval = 1.0;

    private static readonly Dictionary<World, FluidSpace> Spaces = new();
    private static readonly object SpacesLock = new();

    private readonly List<FluidSystem> _systems = new();
    private readonly List<FluidEmitter> _emitters = new();
    private readonly List<FluidSpawnVolume> _spawnVolumes = new();
    private readonly List<FluidDrain> _drains = new();
    private readonly List<FluidSensor> _sensors = new();
    private readonly List<FluidForce> _forces = new();
    private readonly List<FluidContainer> _containers = new();
    private readonly List<Component> _parts = new();
    private readonly FluidSystemStatus[] _status = new FluidSystemStatus[MaxSystems];
    private readonly double[] _containerWrittenAt = new double[MaxSystems];
    private readonly Dictionary<FluidSystem, FluidLedger> _ledgers = new();
    private readonly List<(FluidSystem System, FluidCommand Command)> _commands = new();
    private readonly List<User> _users = new();
    private readonly List<float3> _people = new();
    private ulong _frame;
    private double _nextSensorAt;
    private double _nextPassAt;
    private double _nextLitresAt;
    private UserRoot? _lastRoot;
    private bool _warnedSystems;
    private bool _pathLogged;
    private int _failedHandlers;
    private readonly List<FluidLedgerEntry> _binRound = new();
    private double _nextLedgerCheckAt;
    private readonly Dictionary<FluidSystem, List<int4>> _binsBySystem = new();
    private bool _binRoundOpen;
    private volatile bool _wake;

    public static event Action<FluidSpace>? Created;

    // frame pressure is diagnostic only, it never lowers the user's fluid quality -xlinka
    public static Func<bool>? FramePressed { get; set; }

    public static int Count
    {
        get
        {
            lock (SpacesLock)
                return Spaces.Count;
        }
    }

    private FluidSpace(World world)
    {
        World = world;
        Budget = new FluidBudget(FluidGpuTier.None, world.Name);
        Packer = new FluidFramePacker(this);
        Colliders = new FluidColliderGather(this);
    }

    public World World { get; }

    public Slot? LocalSlot { get; private set; }

    public FluidSpaceDriver? Driver { get; private set; }

    // null on a view-only machine, a headless host, or while the path is still undecided
    public IFluidGpuWorld? Gpu { get; private set; }

    public FluidBudget Budget { get; }

    public FluidFramePacker Packer { get; }

    public FluidColliderGather Colliders { get; }

    // ledger lane coordinator for this world, run through UseHost
    public FluidLedgerWorld? Ledgers { get; private set; }

    // complete bin rounds given to the coordinator, and pages dropped for arriving out of order
    public int BinRounds { get; private set; }

    public int BinPagesDropped { get; private set; }

    public bool IsDestroyed { get; private set; }

    public IReadOnlyList<FluidSystem> Systems => _systems;

    public IReadOnlyList<FluidEmitter> Emitters => _emitters;

    public IReadOnlyList<FluidSpawnVolume> SpawnVolumes => _spawnVolumes;

    public IReadOnlyList<FluidDrain> Drains => _drains;

    public IReadOnlyList<FluidSensor> Sensors => _sensors;

    public IReadOnlyList<FluidForce> Forces => _forces;

    public IReadOnlyList<FluidContainer> Containers => _containers;

    // world updates this space has run
    public ulong Frame => _frame;

    public bool PathDecided => FluidGpu.Current == null || FluidGpu.Current.Path != FluidGpuPath.Pending;

    // None when this world doesn't simulate here -xlinka
    public FluidGpuTier Tier => Gpu != null ? Budget.Tier : FluidGpuTier.None;

    public bool Simulating => Gpu != null && !Budget.View;

    public bool ViewOnly => PathDecided && !Simulating;

    // keeper candidacy needs an active sim and a renderer still drawing -xlinka
    public bool CanKeep => Simulating && Budget.Healthy && FluidGpu.Current?.DrawingInRealTime == true;

    public bool Focused => World.Focus != World.WorldFocus.Background;

    // bumped when systems are added or removed, particles carry their system index so a new order reseeds
    public int LayoutVersion { get; private set; }

    public bool SystemsDirty { get; set; } = true;

    public bool SubstancesDirty { get; set; } = true;

    // last summary that landed and each system's status from it, by system index
    public FluidSummaryHeader LastSummary { get; private set; }

    public int SummariesTaken { get; private set; }

    public ReadOnlySpan<FluidSystemStatus> Status => _status;

    public bool AllAsleep { get; private set; }

    public float Vmax { get; private set; }

    // local user root as last seen, the parts this machine keeps on it, and how many times it came back new
    public UserRoot? LocalRoot { get; private set; }

    public FluidPerson? LocalPerson { get; private set; }

    public FluidContextActions? LocalActions { get; private set; }

    public int Respawns { get; private set; }

    public event Action<FluidSpace>? LocalRootChanged;

    public event Action<FluidSpace>? Updating;

    public event Action<FluidSpace, FluidSummaryView>? SummaryArrived;

    public event Action<FluidSpace, FluidFrameBlock>? Packing;

    public event Action<FluidSpace>? Destroyed;

    public static FluidSpace? Find(World? world)
    {
        if (world == null)
            return null;
        lock (SpacesLock)
            return Spaces.TryGetValue(world, out var space) && !space.IsDestroyed ? space : null;
    }

    // made on first use. call from that world's own update, OnStart counts
    public static FluidSpace? Ensure(World? world)
    {
        var found = Find(world);
        if (found != null)
            return found;
        if (world == null || world.IsDestroyed || world.IsDisposed || world.IsUserspace || world.RootSlot == null)
            return null;

        var space = new FluidSpace(world);
        lock (SpacesLock)
        {
            if (Spaces.TryGetValue(world, out var raced) && !raced.IsDestroyed)
                return raced;
            Spaces[world] = space;
        }
        world.WhenDestroyed += space.OnWorldDestroyed;
        if (space.IsDestroyed)
            return null;
        space.StartLedgers();
        space.BuildLocalSlot();
        try
        {
            Created?.Invoke(space);
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"Fluids: a space helper failed to start in '{world.Name}': {ex.Message}");
        }
        return space;
    }

    // coordinator uses the space's mirrors and command path, adds no rule and writes no ring of its own
    private void StartLedgers()
    {
        try
        {
            var ledgers = FluidLedgerWorld.For(World);
            ledgers.UseHost(LedgerOf, (system, command) => Command(system, command));
            Ledgers = ledgers;
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"Fluids: the ledger coordinator failed to start in '{World.Name}': {ex.Message}");
        }
    }

    // found by component never by name alone, a world slot with that name is user content
    private void BuildLocalSlot()
    {
        var root = World.RootSlot;
        Slot? slot = null;
        foreach (var child in root.LocalChildren)
        {
            if (child is { IsDestroyed: false } && child.GetComponent<FluidSpaceDriver>() is { IsDestroyed: false })
            {
                slot = child;
                break;
            }
        }
        if (slot == null)
        {
            slot = root.AddLocalSlot(SlotName);
            slot.Persistent.Value = false;
            slot.GetOrAttachComponent<ImmutableComponent>();
        }
        LocalSlot = slot;
        Driver = slot.GetOrAttachComponent<FluidSpaceDriver>();
        slot.GetOrAttachComponent<FluidResidueRenderer>();
        slot.GetOrAttachComponent<FluidStainPool>();
        slot.GetOrAttachComponent<FluidFootingApply>();
        slot.GetOrAttachComponent<FluidFootingRestore>();
    }

    internal void Add(Component part)
    {
        if (IsDestroyed || part == null || part.IsDestroyed || _parts.Contains(part))
            return;
        _parts.Add(part);
        switch (part)
        {
            case FluidSystem system:
                if (_systems.Count >= MaxSystems)
                {
                    if (!_warnedSystems)
                    {
                        _warnedSystems = true;
                        LumoraLogger.Warn($"Fluids: '{World.Name}' has more than {MaxSystems} fluid systems; the rest are not simulated");
                    }
                    break;
                }
                _systems.Add(system);
                LayoutVersion++;
                SystemsDirty = true;
                SubstancesDirty = true;
                Guard(() => Ledgers?.Track(system), "tracking a system");
                break;
            case FluidEmitter emitter:
                _emitters.Add(emitter);
                Guard(() => Ledgers?.TrackEmitter(emitter), "tracking an emitter");
                break;
            case FluidSpawnVolume volume:
                _spawnVolumes.Add(volume);
                break;
            case FluidDrain drain:
                _drains.Add(drain);
                break;
            case FluidSensor sensor:
                _sensors.Add(sensor);
                break;
            case FluidForce force:
                _forces.Add(force);
                break;
            case FluidContainer container:
                _containers.Add(container);
                SystemsDirty = true;
                break;
        }
    }

    internal void Remove(Component part)
    {
        if (part == null || !_parts.Remove(part))
            return;
        switch (part)
        {
            case FluidSystem system:
                if (_systems.Remove(system))
                {
                    LayoutVersion++;
                    SystemsDirty = true;
                    SubstancesDirty = true;
                }
                _ledgers.Remove(system);
                LedgerRule?.Forget(system);
                _binsBySystem.Remove(system);
                Guard(() => Ledgers?.Untrack(system), "untracking a system");
                break;
            case FluidEmitter emitter:
                _emitters.Remove(emitter);
                Packer.Forget(emitter);
                break;
            case FluidSpawnVolume volume:
                _spawnVolumes.Remove(volume);
                break;
            case FluidDrain drain:
                _drains.Remove(drain);
                break;
            case FluidSensor sensor:
                _sensors.Remove(sensor);
                break;
            case FluidForce force:
                _forces.Remove(force);
                break;
            case FluidContainer container:
                _containers.Remove(container);
                SystemsDirty = true;
                break;
        }
    }

    public int SystemIndex(FluidSystem? system) => system == null ? -1 : _systems.IndexOf(system);

    public FluidSystem? SystemAt(int index) => (uint)index < (uint)_systems.Count ? _systems[index] : null;

    public FluidContainer? ContainerOf(FluidSystem? system)
    {
        if (system == null)
            return null;
        foreach (var container in _containers)
        {
            if (!container.IsDestroyed && container.Contents.Target == system)
                return container;
        }
        return null;
    }

    public ref readonly FluidSystemStatus StatusOf(int systemIndex)
    {
        if ((uint)systemIndex >= (uint)_status.Length)
            throw new ArgumentOutOfRangeException(nameof(systemIndex));
        return ref _status[systemIndex];
    }

    // first half of the fluid pass, from FluidSpaceDriver.OnUpdate
    internal void Update(float delta)
    {
        if (IsDestroyed)
            return;
        _frame++;
        CheckLocalRoot();
        RefreshGpu();
        TakeSummaries();
        if (Gpu != null && World.Time.TotalTime >= _nextLedgerCheckAt)
        {
            _nextLedgerCheckAt = World.Time.TotalTime + 1.0;
            Budget.ReseedHeld = LedgerBehind();
        }
        // on View nothing runs and no timestamp comes back, so report 0
        if (Gpu != null && Budget.View && Budget.MachineTier != FluidGpuTier.None)
            Budget.Report(0, World.Time.TotalTime);
        // coordinator first so what it judges this update, requests and shares, hits the ring the same update
        if (Ledgers != null)
        {
            try
            {
                Ledgers.Update();
            }
            catch (Exception ex)
            {
                Failed(16, "the ledger coordinator", ex);
            }
        }
        if (World.IsAuthority)
            RunHostTasks();
        if (Simulating)
            Colliders.Gather(_frame);
        Raise(Updating, 2, "an update handler");
    }

    // late update in a focused world, after held things have their final pose
    // update itself in a background world, whose late update the world manager skips
    internal void Pack(float delta)
    {
        var gpu = Gpu;
        if (IsDestroyed || gpu == null || !Simulating)
            return;
        // holds, a world that never ran waits out its load and a mesh collider's grid gets half a second
        if ((World.IsLoading && !Packer.HasRun) || Colliders.Holding)
            return;
        var block = gpu.Block;
        Packer.Pack(block, delta);
        if (_wake)
        {
            _wake = false;
            Packer.WakeAll(block);
        }
        try
        {
            Packing?.Invoke(this, block);
        }
        catch (Exception ex)
        {
            Failed(4, "a packing handler", ex);
        }
        Packer.Finish(block);
        gpu.Submit();
    }

    public void ReseedFromLedger()
    {
        Packer.Opened();
        StaleReseeds++;
    }

    public int StaleReseeds { get; private set; }

    // fluid changed outside the frame block, seed straight into the solver, so the last summary's asleep state is
    // stale
    // next pack wakes every system with a wake box round it which also steps it
    public void Wake()
    {
        AllAsleep = false;
        _wake = true;
    }

    private void Guard(Action action, string what)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            Failed(32, what, ex);
        }
    }

    // a throwing handler from another lane must not take this world's update down, each kind logged once
    private void Raise(Action<FluidSpace>? handlers, int bit, string what)
    {
        if (handlers == null)
            return;
        try
        {
            handlers(this);
        }
        catch (Exception ex)
        {
            Failed(bit, what, ex);
        }
    }

    private void Failed(int bit, string what, Exception ex)
    {
        if ((_failedHandlers & bit) != 0)
            return;
        _failedHandlers |= bit;
        LumoraLogger.Warn($"Fluids: {what} failed in '{World.Name}': {ex.Message}");
    }

    private void CheckLocalRoot()
    {
        var user = World.LocalUser;
        var root = user?.Root;
        if (root != null && (root.IsDestroyed || root.Slot == null || root.Slot.IsDestroyed))
            root = null;
        bool changed = !ReferenceEquals(root, LocalRoot);
        bool lost = root != null && (LocalPerson == null || LocalPerson.IsDestroyed || LocalActions == null || LocalActions.IsDestroyed);
        if (!changed && !lost)
            return;
        LocalRoot = root;
        if (root == null)
        {
            LocalPerson = null;
            LocalActions = null;
        }
        else
        {
            AttachWearerParts(user!, root);
        }
        // new root after another one = respawn, even with a rootless frame between
        if (changed && root != null)
        {
            if (_lastRoot != null && !ReferenceEquals(_lastRoot, root))
                Respawns++;
            _lastRoot = root;
        }
        if (changed)
            Raise(LocalRootChanged, 1, "a respawn handler");
    }

    // wearer's machine, own root. only a wearer-minted FluidPerson is trusted, editors with consent could forge one
    private void AttachWearerParts(User user, UserRoot root)
    {
        LocalPerson = FluidPerson.Ensure(World);
        LocalActions = root.Slot.GetComponent<FluidContextActions>();
    }

    private void RefreshGpu()
    {
        var current = FluidGpu.Current;
        if (current == null || current.Path == FluidGpuPath.Pending)
            return;
        if (!_pathLogged)
        {
            _pathLogged = true;
            if (current.Path != FluidGpuPath.Gpu)
                LumoraLogger.Log($"Fluids: '{World.Name}' is view only here ({current.Status})");
        }
        var machine = current.Path == FluidGpuPath.Gpu ? current.Tier : FluidGpuTier.None;
        int tierVersion = Budget.TierVersion;
        Budget.SetMachineTier(machine);
        if (Budget.TierVersion != tierVersion)
            SubstancesDirty = SystemsDirty = true;
        if (machine != FluidGpuTier.None && Gpu == null)
        {
            Gpu = current.Open(World);
            if (Gpu != null)
            {
                SystemsDirty = true;
                SubstancesDirty = true;
                Packer.Opened();
            }
        }
        else if (machine == FluidGpuTier.None && Gpu != null)
        {
            Gpu = null;
            current.Close(World);
        }
    }

    private void TakeSummaries()
    {
        var gpu = Gpu;
        if (gpu == null)
            return;
        while (gpu.TryTakeSummary(out var summary))
        {
            try
            {
                Consume(gpu, summary);
                SummaryArrived?.Invoke(this, summary);
            }
            catch (Exception ex)
            {
                Failed(8, "a summary handler", ex);
            }
            finally
            {
                gpu.ReturnSummary(summary);
            }
        }
    }

    private void Consume(IFluidGpuWorld gpu, FluidSummaryView summary)
    {
        if (summary.IsEmpty)
            return;
        var header = summary.Header;
        LastSummary = header;
        SummariesTaken++;
        AllAsleep = (header.Flags & FluidLayout.SummaryAllAsleep) != 0 || header.Awake == 0;
        Vmax = float.IsFinite(header.Vmax) ? MathF.Max(0f, header.Vmax) : 0f;

        Array.Clear(_status);
        var systems = summary.Systems;
        for (int i = 0; i < systems.Length && i < _status.Length; i++)
            _status[i] = systems[i];

        Budget.Report(gpu.LastGpuMs, World.Time.TotalTime, FramePressed?.Invoke() ?? true);

        TakeBins(summary, header);

        if (!World.IsAuthority)
        {
            OfferDrains(summary);
            return;
        }
        foreach (var volume in summary.Volumes)
        {
            if (!float.IsFinite(volume.Litres) || volume.Litres < 0f)
                continue;
            if (volume.Kind == FluidFramePacker.VolumeDrain && volume.Index < (uint)_drains.Count)
            {
                var drain = _drains[(int)volume.Index];
                if (!drain.IsDestroyed && volume.Litres > 0f && KeptHere(drain.System.Target))
                    drain.Drained.Value += volume.Litres;
            }
            else if (volume.Kind == FluidFramePacker.VolumeContainer && volume.Index < (uint)_containers.Count)
            {
                var container = _containers[(int)volume.Index];
                int slot = (int)volume.Index;
                if (container.IsDestroyed || !KeptHere(container.Contents.Target) || slot >= _containerWrittenAt.Length)
                    continue;
                double now = World.Time.TotalTime;
                if (now - _containerWrittenAt[slot] < ContainerWriteInterval && MathF.Abs(container.Litres.Value - volume.Litres) < 0.01f)
                    continue;
                _containerWrittenAt[slot] = now;
                container.Litres.Value = volume.Litres;
            }
        }
    }

    // keeper's bins, one page per summary at 192 a page. a round starts at cursor 0, whole once it holds BinTotal
    // entries
    // then each system this machine keeps gets its share, empty included, a complete round with nothing for a system
    // means its fluid is gone
    // a page out of order drops the round
    // only summaries the bin kernel flagged via FluidBinRound.Carries hold a page, so BinTotal 0 on its one page =
    // whole empty round, no flag = no round at all
    private void TakeBins(in FluidSummaryView summary, in FluidSummaryHeader header)
    {
        var bins = summary.Bins;
        if (!FluidBinRound.Carries(header))
            return;
        if (header.BinCursor == 0)
        {
            _binRound.Clear();
            _binRoundOpen = true;
        }
        else if (!_binRoundOpen || header.BinCursor != _binRound.Count)
        {
            _binRoundOpen = false;
            BinPagesDropped++;
            return;
        }
        foreach (var bin in bins)
            _binRound.Add(bin);
        if (_binRound.Count < header.BinTotal)
            return;
        _binRoundOpen = false;
        BinRounds++;
        foreach (var list in _binsBySystem.Values)
            list.Clear();
        foreach (var bin in _binRound)
        {
            var system = SystemAt((int)bin.System);
            if (system == null)
                continue;
            if (!_binsBySystem.TryGetValue(system, out var list))
                _binsBySystem[system] = list = new List<int4>();
            list.Add(bin.Cell);
        }
        _binRound.Clear();
        if (Ledgers == null)
            return;
        foreach (var system in _systems)
        {
            if (!system.IsKeeperHere)
                continue;
            int4[] cells = _binsBySystem.TryGetValue(system, out var list) ? list.ToArray() : Array.Empty<int4>();
            Guard(() => Ledgers.OfferBins(system, cells), "offering bins");
        }
    }

    // guest keeper's drained litres as Drained events, drain RefID then microlitres
    private void OfferDrains(in FluidSummaryView summary)
    {
        if (Ledgers == null)
            return;
        foreach (var volume in summary.Volumes)
        {
            if (volume.Kind != FluidFramePacker.VolumeDrain || volume.Index >= (uint)_drains.Count || !(volume.Litres > 0f) || !float.IsFinite(volume.Litres))
                continue;
            var drain = _drains[(int)volume.Index];
            var system = drain.System.Target ?? FirstKept();
            if (drain.IsDestroyed || system == null || !system.IsKeeperHere)
                continue;
            ulong id = drain.ReferenceID.RawValue;
            int microlitres = (int)Math.Min(int.MaxValue, Math.Round(volume.Litres * 1e6));
            var payload = new int4(FluidRings.Low(id), FluidRings.High(id), microlitres, 0);
            Guard(() => Ledgers.OfferEvent(system, FluidReportKind.Drained, payload), "offering a drain");
        }
    }

    private FluidSystem? FirstKept()
    {
        foreach (var s in _systems)
        {
            if (s.IsKeeperHere)
                return s;
        }
        return null;
    }

    // true while a system simulates clearly more fluid here than its cells hold
    // keeper hasnt binned it yet or nothing bins at all, restarting from the cells would delete it. checked once a second
    private bool LedgerBehind()
    {
        if (SummariesTaken == 0)
            return false;
        var tier = Tier;
        for (int i = 0; i < _systems.Count && i < _status.Length; i++)
        {
            var system = _systems[i];
            if (system.IsDestroyed)
                continue;
            float d = system.SpacingOn(tier);
            double simulated = _status[i].Live * (double)d * d * d * 1000.0;
            if (simulated > 0.05 && system.LedgerLitres() < 0.8 * simulated)
                return true;
        }
        return false;
    }

    // null system = any, a drain with no system takes from every system this machine keeps
    private bool KeptHere(FluidSystem? system)
    {
        if (system != null)
            return system.IsKeeperHere;
        foreach (var s in _systems)
        {
            if (s.IsKeeperHere)
                return true;
        }
        return false;
    }

    // THE HOST'S SIDE
    // runs on every host, headless included

    // host's mirror of a system's ledger, made on first use, null on a guest
    public FluidLedger? LedgerOf(FluidSystem? system)
    {
        if (system == null || system.IsDestroyed || !World.IsAuthority || IsDestroyed)
            return null;
        if (_ledgers.TryGetValue(system, out var ledger))
            return ledger;
        ledger = new FluidLedger(system, EnsureLedgerRule());
        _ledgers[system] = ledger;
        return ledger;
    }

    // one rule per world, only the host and a system's creator for its first 2 s write the saved ledger members
    public FluidLedgerRule? LedgerRule { get; private set; }

    private FluidLedgerRule? EnsureLedgerRule()
    {
        if (LedgerRule != null || !World.IsAuthority)
            return LedgerRule;
        var permissions = World.DataModelPermissions;
        if (permissions == null)
            return null;
        LedgerRule = new FluidLedgerRule(World);
        permissions.AddRule(LedgerRule);
        return LedgerRule;
    }

    // ring is sized in its own send before its first entry so a command in the ring's first frame waits one update
    // point in the system's space, seed 0 takes one from the frame
    public void Command(FluidSystem system, FluidCommandKind kind, float litres = 0f, float3 point = default, float radius = 0f, int origin = FluidCommand.AnyOrigin, int substance = 0, float3 velocity = default, int seed = 0)
    {
        if (system == null || system.IsDestroyed || !World.IsAuthority || IsDestroyed)
            return;
        if (seed == 0)
            seed = unchecked((int)((_frame + (ulong)_commands.Count + 1) * 2654435761UL));
        _commands.Add((system, new FluidCommand(kind, origin, point, radius, litres, substance, seed, velocity)));
    }

    public void Command(FluidSystem system, in FluidCommand command)
    {
        if (command.Seed != 0)
        {
            if (system == null || system.IsDestroyed || !World.IsAuthority || IsDestroyed)
                return;
            _commands.Add((system, command));
            return;
        }
        Command(system, command.Kind, command.Litres, command.Point, command.Radius, command.Origin, command.Substance, command.Velocity);
    }

    private void RunHostTasks()
    {
        foreach (var system in _systems)
            EnsureLedgerRule()?.Note(system);
        if (World.IsLoading)
            return;
        WriteCommands();
        foreach (var volume in _spawnVolumes)
            volume.FillOnHost(this);

        double now = World.Time.TotalTime;
        if (now >= _nextPassAt && _ledgers.Count > 0)
        {
            _nextPassAt = now + SensorInterval;
            int rate = World.RootSlot?.GetComponent<FluidWorldRules>()?.LedgerBytesPerSecond.Value ?? 4096;
            CollectPeople();
            foreach (var (system, ledger) in _ledgers)
            {
                if (!system.IsDestroyed)
                    ledger.Pass(now, rate, _people);
            }
        }
        if (now >= _nextSensorAt)
        {
            _nextSensorAt = now + SensorInterval;
            foreach (var sensor in _sensors)
                sensor.MeasureOnHost(this);
        }
        if (now >= _nextLitresAt)
        {
            _nextLitresAt = now + 1.0;
            using (World.DataModelPermissions?.EnterSystemBypass())
            {
                foreach (var system in _systems)
                {
                    float litres = (float)system.LedgerLitres();
                    if (MathF.Abs(system.Litres.Value - litres) > 1e-4f)
                        system.Litres.Value = litres;
                }
            }
        }
    }

    private void WriteCommands()
    {
        if (_commands.Count == 0)
            return;
        using var bypass = World.DataModelPermissions?.EnterSystemBypass();
        for (int i = 0; i < _commands.Count; i++)
        {
            var (system, command) = _commands[i];
            if (system.IsDestroyed)
            {
                _commands.RemoveAt(i--);
                continue;
            }
            if (system.Commands.Count != FluidSystem.CommandRingLength)
            {
                FluidRings.EnsureLength(system.Commands, FluidSystem.CommandRingLength);
                continue;
            }
            command.Write(out var a, out var b);
            FluidRings.Write(system.Commands, system.CommandSequence, a, b);
            _commands.RemoveAt(i--);
        }
    }

    private void CollectPeople()
    {
        _people.Clear();
        World.GetAllUsers(_users);
        foreach (var user in _users)
        {
            if (user?.Root is { IsDestroyed: false } root)
                _people.Add(root.HeadPosition);
        }
    }

    private void OnWorldDestroyed(World world)
    {
        if (IsDestroyed)
            return;
        IsDestroyed = true;
        lock (SpacesLock)
        {
            if (Spaces.TryGetValue(world, out var space) && ReferenceEquals(space, this))
                Spaces.Remove(world);
        }
        // device defers the real release until the GPU is done with the frame
        try
        {
            FluidGpu.Current?.Close(world);
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"Fluids: closing '{world.Name}' on the device failed: {ex.Message}");
        }
        Gpu = null;
        try
        {
            Destroyed?.Invoke(this);
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"Fluids: a space helper failed to stop in '{world.Name}': {ex.Message}");
        }
        if (LedgerRule != null)
        {
            try
            {
                World.DataModelPermissions?.RemoveRule(LedgerRule);
            }
            catch (Exception)
            {
                // world permissions may already be torn down with it
            }
            LedgerRule = null;
        }
        _ledgers.Clear();
        _commands.Clear();
        _parts.Clear();
        _systems.Clear();
        _emitters.Clear();
        _spawnVolumes.Clear();
        _drains.Clear();
        _sensors.Clear();
        _forces.Clear();
        _containers.Clear();
        Packer.Clear();
        Colliders.Clear();
        LocalRoot = null;
        _lastRoot = null;
        LocalPerson = null;
        LocalActions = null;
        LocalRootChanged = null;
        Updating = null;
        SummaryArrived = null;
        Packing = null;
        Destroyed = null;
    }
}
