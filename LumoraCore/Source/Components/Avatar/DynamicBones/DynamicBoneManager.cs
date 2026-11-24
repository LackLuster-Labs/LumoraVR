// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Math;
using Logger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components;

// each chain keeps its UpdateOrder, first to tick flushes all at or before its order
// a flush gathers every chains inputs on the world thread, solves them on the pool and writes bones back in list
// order. slots only ever get touched here, workers see nothing but each chains own arrays -xlinka
public sealed class DynamicBoneManager
{
    private static readonly ConditionalWeakTable<World, DynamicBoneManager> Managers = new();

    // ms per frame, above this logs once per world. report only never cut chains, half the rooms hair freezing is
    // way worse than the frame it saves
    // the number is the 60Hz frame slack for secondary motion
    private const double BudgetMilliseconds = 2.0;

    private const int BudgetStrikes = 3;
    private const ulong BudgetWarmupFrames = 120;

    // how often missing hand tools get re-resolved. the lookup walks the user hierarchy and allocates so never per frame
    private const double ToolScanInterval = 1.0;

    // off runs every chain start to finish on the world thread one after another, for a machine whose pool is playing
    // up
    // bones come out the same either way
    public static bool ParallelChains = true;

    // a wave goes to the pool only past this many particles, about 80 us of solve
    // under it waking the workers costs more than the solve and a worker the os parks mid chain holds the world
    // thread for its whole slice. same bones either way -xlinka
    internal static int ParallelWork = 256;

    private readonly World _world;
    private readonly List<DynamicBoneChain> _chains = new();
    private readonly List<IPlayerColliderSource> _colliderSources = new();
    private readonly List<Tool> _localTools = new();
    private readonly List<bool> _localToolGrip = new();
    private UserRoot? _scannedRoot;
    private int _emptyToolScans;

    private static readonly Comparison<DynamicBoneChain> ByUpdateOrder =
        static (a, b) => a.UpdateOrder.CompareTo(b.UpdateOrder);

    private DynamicBoneColliderShape[] _playerColliders = new DynamicBoneColliderShape[16];
    private int _playerColliderCount;

    private bool _orderDirty;
    private ulong _frame = ulong.MaxValue;
    private int _cursor;
    private double _frameMilliseconds;
    private double _framePausedMilliseconds;
    private ulong _framesRun;
    private int _budgetStrikes;
    private ulong _strikeFrame;
    private bool _budgetReported;

    private float3 _localHead;
    private bool _hasLocalHead;
    private Slot? _localHeadSlot;
    private double _nextHeadScan = double.NegativeInfinity;

    private double _nextToolScan = double.NegativeInfinity;

    private readonly DynamicBoneOrder _order = new();
    private readonly ParticleStepScheduler _scheduler;
    private DynamicBoneChain[] _batch = Array.Empty<DynamicBoneChain>();
    private DynamicBoneChain[] _wave = Array.Empty<DynamicBoneChain>();
    private int[] _levels = Array.Empty<int>();
    private int[] _sorted = Array.Empty<int>();
    private int[] _levelStart = Array.Empty<int>();
    private long _gatherTicks, _solveTicks, _applyTicks;

    // a collider several chains share comes out of its slot once a wave. nothing in a waves gather moves a slot
    // another
    // chain of the same wave reads so a second look would find the same shape
    private readonly Dictionary<IDynamicBoneCollider, int> _waveShapeAt = new(ReferenceEqualityComparer.Instance);
    private DynamicBoneColliderShape[] _waveShapes = new DynamicBoneColliderShape[64];
    private int _waveShapeCount;
    private bool _waveShapesOpen;

    private DynamicBoneManager(World world)
    {
        _world = world;
        _scheduler = new ParticleStepScheduler(SolveOne);
    }

    public static DynamicBoneManager? For(World? world)
        => world == null ? null : Managers.GetValue(world, static w => new DynamicBoneManager(w));

    // the one a world already has, none made, a save asks without wanting chains -xlinka
    internal static DynamicBoneManager? Existing(World? world)
        => world != null && Managers.TryGetValue(world, out var manager) ? manager : null;

    public World World => _world;

    public int ChainCount => _chains.Count;

    internal IReadOnlyList<DynamicBoneChain> Chains => _chains;

    public int ColliderSourceCount => _colliderSources.Count;

    public int PlayerColliderCount => _playerColliderCount;

    // wall time of the last frame's chains, all passes summed
    public double LastFrameMilliseconds => _frameMilliseconds;

    // the share of that a collection had every thread stopped for
    public double LastPausedMilliseconds => _framePausedMilliseconds;

    // paused chains don't count
    public int LastSimulatedChains { get; private set; }

    public bool BudgetExceeded => _budgetReported;

    // split pass this frame, gather and apply are world thread time and solve is wall time. all zero on the
    // single-thread pass
    public double LastGatherMilliseconds => _gatherTicks * 1000.0 / Stopwatch.Frequency;

    public double LastSolveMilliseconds => _solveTicks * 1000.0 / Stopwatch.Frequency;

    public double LastApplyMilliseconds => _applyTicks * 1000.0 / Stopwatch.Frequency;

    public int LastWaves { get; private set; }

    public int ConflictRebuilds => _order.Rebuilds;

    public double LastConflictMilliseconds => _order.LastRebuildMilliseconds;

    internal DynamicBoneColliderShape[] PlayerColliders => _playerColliders;

    internal bool TryGetShape(IDynamicBoneCollider collider, out DynamicBoneColliderShape shape)
    {
        if (!_waveShapesOpen)
            return collider.TryGetShape(out shape);
        if (_waveShapeAt.TryGetValue(collider, out int at))
        {
            shape = at >= 0 ? _waveShapes[at] : default;
            return at >= 0;
        }
        if (!collider.TryGetShape(out shape))
        {
            _waveShapeAt[collider] = -1;
            return false;
        }
        if (_waveShapeCount == _waveShapes.Length)
            Array.Resize(ref _waveShapes, _waveShapes.Length * 2);
        _waveShapes[_waveShapeCount] = shape;
        _waveShapeAt[collider] = _waveShapeCount++;
        return true;
    }

    internal bool HasLocalHead => _hasLocalHead;

    internal float3 LocalHeadPosition => _localHead;

    internal void Register(DynamicBoneChain chain)
    {
        if (chain == null || _chains.Contains(chain))
            return;
        _chains.Add(chain);
        _orderDirty = true;
        _order.MarkDirty();
    }

    internal void Unregister(DynamicBoneChain chain)
    {
        if (chain == null)
            return;
        int index = _chains.IndexOf(chain);
        if (index < 0)
            return;
        _chains.RemoveAt(index);
        _order.MarkDirty();
        // the flush cursor indexes this list, a removal mid-frame has to move it or the chain that slides into the
        // freed slot gets fucking skipped
        if (index < _cursor)
            _cursor--;
    }

    internal void NoteUpdateOrderChanged()
    {
        _orderDirty = true;
        _order.MarkDirty();
    }

    internal void NoteSlotsChanged() => _order.MarkDirty();

    internal void Register(IPlayerColliderSource source)
    {
        if (source != null && !_colliderSources.Contains(source))
            _colliderSources.Add(source);
    }

    internal void Unregister(IPlayerColliderSource source)
    {
        if (source != null)
            _colliderSources.Remove(source);
    }

    // every chain calls this from its input pass. first call opens the frame, each call drains every chain at or
    // before the callers update order
    internal void Tick(DynamicBoneChain caller)
    {
        if (_world == null || _world.IsDisposed || _world.IsDestroyed)
            return;

        // background world chains arent on screen and its render nodes are frozen anyway
        if (_world.Focus == World.WorldFocus.Background)
            return;

        ulong frame = _world.Time?.UpdateIndex ?? 0;
        if (frame != _frame)
            BeginFrame(frame);

        if (_orderDirty)
        {
            _chains.Sort(ByUpdateOrder);
            _orderDirty = false;
            _order.MarkDirty();
            // the sort moved chains under the cursor, already-stepped chains have a frame stamp so restarting cant
            // double-step them
            _cursor = 0;
        }

        int callerOrder = caller.UpdateOrder;
        // the rest of a group the first chain already flushed
        if (_cursor >= _chains.Count || _chains[_cursor] is { IsDestroyed: false } next && next.UpdateOrder > callerOrder)
            return;

        // clamped Delta not SmoothDelta, SmoothDelta has no ceiling, a load hitch gives a 0.2 s step and hair whips
        // like mad
        // soft bodies avoid it for the same reason -xlinka
        float delta = _world.Time?.Delta ?? (1f / 60f);
        long paused = GC.GetTotalPauseDuration().Ticks;
        long start = Stopwatch.GetTimestamp();

        // a world past Running gets torn down on this thread a few steps later, no pool work into that
        if (ParallelChains && _world.State == World.WorldState.Running)
        {
            RunSplit(callerOrder, delta);
        }
        else
        {
            while (_cursor < _chains.Count)
            {
                var chain = _chains[_cursor];
                if (chain == null || chain.IsDestroyed)
                {
                    _chains.RemoveAt(_cursor);
                    _order.MarkDirty();
                    continue;
                }
                if (chain.UpdateOrder > callerOrder)
                    break;

                _cursor++;
                if (RunChain(chain, delta))
                    LastSimulatedChains++;
            }
        }

        _frameMilliseconds += (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
        _framePausedMilliseconds += (GC.GetTotalPauseDuration().Ticks - paused) / (double)TimeSpan.TicksPerMillisecond;
    }

    internal void EnsurePlayerColliders()
    {
        if (_world == null || _world.IsDisposed || _world.IsDestroyed)
            return;
        if (_world.Focus == World.WorldFocus.Background)
            return;

        ulong frame = _world.Time?.UpdateIndex ?? 0;
        if (frame != _frame)
            BeginFrame(frame);
    }

    private void BeginFrame(ulong frame)
    {
        ReportBudget();
        _frame = frame;
        _cursor = 0;
        _frameMilliseconds = 0.0;
        _framePausedMilliseconds = 0.0;
        LastSimulatedChains = 0;
        _gatherTicks = _solveTicks = _applyTicks = 0;
        LastWaves = 0;
        _framesRun++;

        ResolveLocalHead();
        GatherPlayerColliders();
        PollLocalGrabs();
    }

    private bool RunChain(DynamicBoneChain chain, float delta)
    {
        try
        {
            return chain.RunManagedSimulation(this, delta);
        }
        catch (Exception ex)
        {
            Disable(chain, ex);
            return false;
        }
    }

    // one bad chain mustnt take the rest of the worlds hair down with it, disabled so it reports once not every frame
    private static void Disable(DynamicBoneChain chain, Exception ex)
    {
        Logger.Error($"DynamicBoneManager: chain simulation threw, disabling it - {ex.Message}");
        chain.Enabled.Value = false;
    }

    // SPLIT PASS
    private void RunSplit(int callerOrder, float delta)
    {
        int count = 0;
        while (_cursor < _chains.Count)
        {
            var chain = _chains[_cursor];
            if (chain == null || chain.IsDestroyed)
            {
                _chains.RemoveAt(_cursor);
                _order.MarkDirty();
                continue;
            }
            if (chain.UpdateOrder > callerOrder)
                break;

            _cursor++;
            if (count == _batch.Length)
                Array.Resize(ref _batch, System.Math.Max(16, count * 2));
            _batch[count++] = chain;
        }
        if (count == 0)
            return;
        if (count == 1)
        {
            if (RunChain(_batch[0], delta))
                LastSimulatedChains++;
            _batch[0] = null!;
            return;
        }

        if (_order.Stale)
            _order.Rebuild(_chains);
        int from = _cursor - count;
        if (_levels.Length < count)
        {
            int size = System.Math.Max(count, 16);
            _levels = new int[size];
            _sorted = new int[size];
            _wave = new DynamicBoneChain[size];
            _levelStart = new int[size + 2];
        }

        // a chains wave is one past the latest earlier chain it clashes with. one that steps alone waits for every
        // chain
        // before it and every chain after waits for it
        int top = -1, floor = 0;
        for (int k = 0; k < count; k++)
        {
            var chain = _batch[k];
            int level = floor;
            if (chain.StepAlone || chain.OrderId != from + k || _order.Alone(chain.OrderId))
            {
                level = top + 1;
                floor = level + 1;
            }
            else
            {
                foreach (int earlier in _order.Earlier(chain.OrderId))
                {
                    int j = earlier - from;
                    if (j >= 0 && j < k && _levels[j] >= level)
                        level = _levels[j] + 1;
                }
            }
            _levels[k] = level;
            if (level > top)
                top = level;
        }

        // by wave, list order kept inside each
        int waves = top + 1;
        Array.Clear(_levelStart, 0, waves + 1);
        for (int k = 0; k < count; k++)
            _levelStart[_levels[k] + 1]++;
        for (int w = 0; w < waves; w++)
            _levelStart[w + 1] += _levelStart[w];
        for (int k = 0; k < count; k++)
            _sorted[_levelStart[_levels[k]]++] = k;

        try
        {
            int at = 0;
            for (int w = 0; w < waves; w++)
            {
                int end = _levelStart[w];
                long t0 = Stopwatch.GetTimestamp();
                int stepping = 0;
                long work = 0;
                _waveShapesOpen = true;
                for (; at < end; at++)
                {
                    var chain = _batch[_sorted[at]];
                    if (!chain.IsDestroyed && BeginChain(chain, delta))
                    {
                        _wave[stepping++] = chain;
                        work += chain.StepWork;
                    }
                }
                CloseWaveShapes();
                long t1 = Stopwatch.GetTimestamp();
                if (stepping > 1 && work >= ParallelWork && _world.State == World.WorldState.Running)
                    _scheduler.Run(stepping);
                else
                    for (int i = 0; i < stepping; i++)
                        SolveOne(i);
                long t2 = Stopwatch.GetTimestamp();
                for (int i = 0; i < stepping; i++)
                {
                    if (FinishChain(_wave[i]))
                        LastSimulatedChains++;
                    _wave[i] = null!;
                }
                long t3 = Stopwatch.GetTimestamp();
                _gatherTicks += t1 - t0;
                _solveTicks += t2 - t1;
                _applyTicks += t3 - t2;
                LastWaves++;
            }
        }
        finally
        {
            CloseWaveShapes();
            Array.Clear(_batch, 0, count);
        }
    }

    private void CloseWaveShapes()
    {
        _waveShapesOpen = false;
        if (_waveShapeCount == 0 && _waveShapeAt.Count == 0)
            return;
        _waveShapeAt.Clear();
        Array.Clear(_waveShapes, 0, _waveShapeCount);
        _waveShapeCount = 0;
    }

    private bool BeginChain(DynamicBoneChain chain, float delta)
    {
        try
        {
            return chain.BeginStep(this, delta);
        }
        catch (Exception ex)
        {
            Disable(chain, ex);
            return false;
        }
    }

    // on a pool thread, a chains own arrays and fuck all else
    private void SolveOne(int index)
    {
        var chain = _wave[index];
        try
        {
            chain.SolveStep();
        }
        catch (Exception ex)
        {
            chain.StepFailure = ex;
        }
    }

    private bool FinishChain(DynamicBoneChain chain)
    {
        var failure = chain.StepFailure;
        if (failure != null)
        {
            chain.StepFailure = null;
            Disable(chain, failure);
            return false;
        }
        if (chain.IsDestroyed)
            return false;
        try
        {
            chain.FinishStep();
            return true;
        }
        catch (Exception ex)
        {
            Disable(chain, ex);
            return false;
        }
    }

    // judge the budget once per completed frame and subtract GC pauses from chain time - xlinka
    private void ReportBudget()
    {
        if (_budgetReported || _frame == ulong.MaxValue || _framesRun < BudgetWarmupFrames)
            return;
        double own = _frameMilliseconds - _framePausedMilliseconds;
        if (own <= BudgetMilliseconds)
        {
            _budgetStrikes = 0;
            return;
        }
        _budgetStrikes = _budgetStrikes > 0 && _frame == _strikeFrame + 1 ? _budgetStrikes + 1 : 1;
        _strikeFrame = _frame;
        if (_budgetStrikes < BudgetStrikes)
            return;

        _budgetReported = true;
        Logger.Warn($"DynamicBoneManager: {_chains.Count} chains cost {own:F2}ms in a frame " +
                    $"(budget {BudgetMilliseconds:F2}ms, {BudgetStrikes} frames running, {LastSimulatedChains} simulated, " +
                    $"{_playerColliderCount} player colliders, gather {LastGatherMilliseconds:F2} solve {LastSolveMilliseconds:F2} " +
                    $"apply {LastApplyMilliseconds:F2}ms over {LastWaves} waves, {_framePausedMilliseconds:F2}ms of collector " +
                    $"pause left out). Nothing was dropped; reported once per world.");
    }

    private void ResolveLocalHead()
    {
        if (_localHeadSlot == null || _localHeadSlot.IsDestroyed)
        {
            _hasLocalHead = false;
            _localHeadSlot = null;

            double now = _world.Time?.TotalTime ?? 0d;
            if (now < _nextHeadScan)
                return;
            _nextHeadScan = now + ToolScanInterval;

            var head = _world.LocalUser?.Root?.HeadSlot;
            if (head == null || head.IsDestroyed)
                return;
            _localHeadSlot = head;
        }

        _localHead = _localHeadSlot.GlobalPosition;
        _hasLocalHead = true;
    }

    // PLAYER COLLIDERS
    private void GatherPlayerColliders()
    {
        _playerColliderCount = 0;

        for (int i = _colliderSources.Count - 1; i >= 0; i--)
        {
            var source = _colliderSources[i];
            if (source == null || source.IsDestroyed)
            {
                _colliderSources.RemoveAt(i);
                continue;
            }
            source.Contribute(this);
        }
    }

    // called by collider sources during the gather. grows the array, steady state doesnt reallocate once the user
    // count settles
    // the shape carries its world AABB so a chain can cull a hand across the room cheaply
    internal void AddPlayerCollider(in float3 a, in float3 b, float radius, User? owner)
    {
        if (radius <= 0f)
            return;
        if (_playerColliderCount >= _playerColliders.Length)
            Array.Resize(ref _playerColliders, _playerColliders.Length * 2);

        _playerColliders[_playerColliderCount++] = float3.DistanceSquared(a, b) > 1e-8f
            ? DynamicBoneColliderShape.FromCapsule(in a, in b, radius, owner)
            : DynamicBoneColliderShape.FromSphere(in a, radius, owner);
    }

    // LOCAL HAND GRAB
    // bones carry no colliders so physical overlap never finds one, poll chains on the frame the grip closes
    // through Grabber.TryGrab not the chain directly, grip release runs ReleaseAll and the chain lets go -xlinka
    private void PollLocalGrabs()
    {
        var root = _world.LocalUser?.Root;
        if (root == null || root.IsDestroyed)
        {
            _localTools.Clear();
            _localToolGrip.Clear();
            return;
        }

        bool anyGrabbable = false;
        for (int i = 0; i < _chains.Count; i++)
        {
            var chain = _chains[i];
            if (chain != null && !chain.IsDestroyed && chain.Enabled.Value && chain.AllowGrab.Value)
            {
                anyGrabbable = true;
                break;
            }
        }
        if (!anyGrabbable)
            return;

        RefreshLocalTools(root);

        for (int i = 0; i < _localTools.Count; i++)
        {
            var tool = _localTools[i];
            if (tool == null || tool.IsDestroyed)
                continue;

            bool grip = tool.GripHeld;
            bool wasHeld = _localToolGrip[i];
            _localToolGrip[i] = grip;
            if (!grip || wasHeld)
                continue;

            var grabber = tool.Grabber;
            // tool resolves its own grab before this poll sees the edge, so a busy hand here is no race
            if (grabber == null || grabber.IsDestroyed || grabber.IsHoldingObjects)
                continue;

            TryGrabNearestChain(grabber);
        }
    }

    private void TryGrabNearestChain(Grabber grabber)
    {
        var hand = grabber.Slot;
        if (hand == null || hand.IsRemoved)
            return;

        float3 point = hand.GlobalPosition;
        DynamicBoneChain? best = null;
        int bestBone = -1;
        float bestDistance = float.MaxValue;

        for (int i = 0; i < _chains.Count; i++)
        {
            var chain = _chains[i];
            if (chain == null || chain.IsDestroyed || !chain.Enabled.Value)
                continue;
            if (!chain.CanGrab(grabber))
                continue;

            int bone = chain.FindGrabbableBone(point, out float distance);
            if (bone < 0 || distance >= bestDistance)
                continue;

            best = chain;
            bestBone = bone;
            bestDistance = distance;
        }

        best?.BeginHandGrab(grabber, bestBone);
    }

    private void RefreshLocalTools(UserRoot root)
    {
        if (!ReferenceEquals(root, _scannedRoot))
        {
            _scannedRoot = root;
            _emptyToolScans = 0;
            _localTools.Clear();
            _localToolGrip.Clear();
        }

        bool stale = _localTools.Count == 0;
        for (int i = 0; i < _localTools.Count && !stale; i++)
        {
            var tool = _localTools[i];
            if (tool == null || tool.IsDestroyed || tool.Slot == null || tool.Slot.IsRemoved)
                stale = true;
        }
        if (!stale)
            return;

        if (_localTools.Count == 0 && _emptyToolScans >= 3)
            return;

        double now = _world.Time?.TotalTime ?? 0d;
        if (now < _nextToolScan)
            return;
        _nextToolScan = now + ToolScanInterval;

        _localTools.Clear();
        _localToolGrip.Clear();
        var slot = root.Slot;
        if (slot == null || slot.IsRemoved)
            return;

        foreach (var tool in OwnParts.Components<HandTool>(slot))
        {
            _localTools.Add(tool);
            _localToolGrip.Add(tool.GripHeld);
        }
        _emptyToolScans = _localTools.Count == 0 ? _emptyToolScans + 1 : 0;
    }
}
