// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using Lumora.Core.Components.Scripting;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// after links are granted and before components update so script writes land before any read this frame
// events raised by events run next frame so a chain cant hold the frame. the one stop is MaxCallMilliseconds -xlinka
public sealed class ScriptScheduler
{
    public const double WarnCallMs = 100.0;
    public const double WarnFrameMs = 16.0;

    private readonly World _world;
    private readonly List<ScriptGroupRuntime> _runtimes = new();
    private bool _snapshotDirty;

    // each pass gets its own snapshot so only the scripts it cares about get visited, roles are fixed at start
    // the pass buffers get reused and refilled at most once a frame - xlinka
    private readonly RuntimeList _snapshot = new(null);
    private readonly RuntimeList _updaters = new(static runtime => runtime.WantsUpdate);
    private readonly RuntimeList _watchers = new(static runtime => runtime.WatchesConditions);
    private readonly RuntimeList _drivers = new(static runtime => runtime.DrivesHere);

    private sealed class RuntimeList
    {
        private readonly Func<ScriptGroupRuntime, bool>? _keep;
        private ScriptGroupRuntime[] _items = Array.Empty<ScriptGroupRuntime>();
        private int _count;

        public RuntimeList(Func<ScriptGroupRuntime, bool>? keep) => _keep = keep;

        public ReadOnlySpan<ScriptGroupRuntime> Items => _items.AsSpan(0, _count);

        public void Refill(List<ScriptGroupRuntime> from)
        {
            int was = _count;
            if (_items.Length < from.Count)
                _items = new ScriptGroupRuntime[System.Math.Max(16, from.Count * 2)];
            _count = 0;
            foreach (var runtime in from)
            {
                if (_keep == null || _keep(runtime))
                    _items[_count++] = runtime;
            }
            if (was > _count)
                Array.Clear(_items, _count, was - _count);
        }
    }

    private readonly List<ScriptGroupRuntime> _due = new();
    private readonly List<(ScriptNodeGroup Group, System.Threading.Tasks.Task Compile)> _compiles = new();

    public double LastUpdateMs { get; private set; }

    public int Count => _runtimes.Count;

    public ScriptPhaseStats Phase { get; } = new();

    public ScriptNodeGroups Groups { get; }

    public ScriptUndoHub Undo { get; }

    public ScriptUserAsks UserAsks { get; }

    // one cached delegate for the frame update, not a fresh one per script per frame
    private FrameTick _tick;
    private readonly Func<ScriptRunner, ScriptCallResult> _raiseTick;
    private static readonly Func<ScriptRunner, ScriptCallResult> RaiseCheck = static runner => runner.Raise(new ConditionCheck());

    internal ScriptScheduler(World world)
    {
        _raiseTick = runner => runner.Raise(_tick);
        _world = world;
        Groups = new ScriptNodeGroups(world);
        Undo = new ScriptUndoHub(world);
        UserAsks = new ScriptUserAsks(world);
        ScriptEnvironment.WarmUp();
    }

    // groups waiting on a worker compile, resumed when it lands
    internal void AwaitCompile(ScriptNodeGroup group, System.Threading.Tasks.Task compile) => _compiles.Add((group, compile));

    public int CompilesWaiting => _compiles.Count;

    internal void Add(ScriptGroupRuntime runtime)
    {
        _runtimes.Add(runtime);
        _snapshotDirty = true;
        _started++;
    }

    // runs started and the regroup count, read at the start of a lap so its line can say what it rebuilt
    private int _started;
    private int _startedAtLap;
    private int _regroupsAtLap;
    private int _lapStarted;
    private bool _lapRegrouped;

    internal void Remove(ScriptGroupRuntime runtime)
    {
        if (_runtimes.Remove(runtime))
            _snapshotDirty = true;
    }

    public void Update(float delta)
    {
        long start = Stopwatch.GetTimestamp();
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        long pausedAt = GC.GetTotalPauseDuration().Ticks;
        _startedAtLap = _started;
        _regroupsAtLap = Groups.Regroups;
        Array.Clear(_partTicks);
        Array.Clear(_partBytes);
        Mark();
        _heaviest = null;
        _heaviestMs = 0;
        _ranLastFrame = 0;

        Groups.Tick(_world.Time.TotalTime);

        for (int i = _compiles.Count - 1; i >= 0; i--)
        {
            var (group, compile) = _compiles[i];
            if (!compile.IsCompleted)
                continue;
            _compiles.RemoveAt(i);
            if (!group.IsDestroyed)
                group.Reconcile();
        }

        double now = _world.Time.TotalTime;

        Undo.Update(now);
        UserAsks.Update(now);
        Charge(PartGraphs);

        var runtimes = Snapshot();
        if (runtimes.Length == 0)
        {
            LastUpdateMs = 0;
            LastPausedMs = 0;
            _lapStarted = _started - _startedAtLap;
            _lapRegrouped = Groups.Regroups != _regroupsAtLap;
            Phase.EndFrame(now, 0, 0, GC.GetAllocatedBytesForCurrentThread() - allocated);
            return;
        }

        _due.Clear();
        foreach (var runtime in runtimes)
        {
            runtime.QueueDueTimers(now);
            if (!runtime.Held && runtime.TakeDue())
                _due.Add(runtime);
        }
        Charge(PartSources);

        double spent = Pass(runtimes, now, delta);
        Mark();
        UserAsks.Flush();
        foreach (var runtime in runtimes)
        {
            if (runtime.EndsAfterLastCalls)
                runtime.Dispose();
        }

        Charge(PartClose);
        LastUpdateMs = (Stopwatch.GetTimestamp() - start) * 1000.0 / Stopwatch.Frequency;
        LastPausedMs = System.Math.Clamp((GC.GetTotalPauseDuration().Ticks - pausedAt) / (double)TimeSpan.TicksPerMillisecond, 0.0, LastUpdateMs);
        _lapStarted = _started - _startedAtLap;
        _lapRegrouped = Groups.Regroups != _regroupsAtLap;

        _heaviestNodes = string.Empty;
        foreach (var runtime in runtimes)
        {
            string nodes = string.Empty;
            if (runtime.FrameMs > 0)
            {
                _ranLastFrame++;
                var costs = runtime.Runner.Context.NodeCosts;
                if (runtime.FrameMs >= WarnFrameMs)
                    nodes = costs.Take();
                else
                    costs.Clear();
                if (runtime.FrameMs > _heaviestMs)
                {
                    _heaviestMs = runtime.FrameMs;
                    _heaviest = runtime.Group;
                    _heaviestNodes = nodes;
                }
            }
            runtime.Stats.EndFrame(now);
            if (runtime.FrameMs >= WarnFrameMs && runtime.CanRun)
                runtime.Runner.Context.Warn(ScriptWarning.HeavyFrame, $"its calls took {runtime.FrameMs:0.#} ms of one frame"
                    + (nodes.Length > 0 ? $"; sampled host calls: {nodes}" : ""));
            runtime.FrameMs = 0;
        }
        Phase.EndFrame(now, LastUpdateMs, spent, GC.GetAllocatedBytesForCurrentThread() - allocated);
    }

    // last frame's heaviest group, kept so a stall line can name it after the lap has reset its numbers
    private ScriptNodeGroup? _heaviest;
    private double _heaviestMs;
    private string _heaviestNodes = string.Empty;
    private int _ranLastFrame;

    // where the upkeep went, by time and by what it made. a lap that made 16 MB in a log had no way to say where
    // it went - xlinka
    private const int PartGraphs = 0;
    private const int PartSources = 1;
    private const int PartDrives = 2;
    private const int PartClose = 3;
    private static readonly string[] UpkeepParts = { "graphs and their checks", "event sources", "drive writes", "closing the lap" };
    private readonly long[] _partTicks = new long[4];
    private readonly long[] _partBytes = new long[4];
    private long _markTicks;
    private long _markBytes;

    private void Mark()
    {
        _markTicks = Stopwatch.GetTimestamp();
        _markBytes = GC.GetAllocatedBytesForCurrentThread();
    }

    private void Charge(int part)
    {
        long ticks = Stopwatch.GetTimestamp();
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        _partTicks[part] += ticks - _markTicks;
        _partBytes[part] += bytes - _markBytes;
        _markTicks = ticks;
        _markBytes = bytes;
    }

    // collector stops inside the lap, the calls already leave them out so before this they all landed on the upkeep.
    // a 72 ms upkeep in a log was a 70 ms gen1 stop and 2 ms of upkeep - xlinka
    public double LastPausedMs { get; private set; }

    internal string DescribeLastFrame()
    {
        double upkeep = System.Math.Max(0, LastUpdateMs - Phase.LastScriptsMs - LastPausedMs);
        string heaviest = _heaviest != null ? $", heaviest on {_heaviest.Slot?.Name.Value ?? "a removed object"} {_heaviestMs:F0}ms" : "";
        if (_heaviest != null && _heaviestNodes.Length > 0)
            heaviest += $" ({_heaviestNodes})";
        string paused = LastPausedMs >= 1.0 ? $", collector {LastPausedMs:F0}ms" : "";
        // what the upkeep rebuilt, a graph's nodes read again for a check, a regroup or a run started over
        string rebuilt = "";
        var (boards, read, readMs) = NodeBoard.ChecksThisFrame(_world);
        if (boards > 0)
            rebuilt += $", {read} nodes read for checks of {boards} graph(s) in {readMs:F0}ms";
        if (_lapRegrouped)
            rebuilt += $", regrouped {Groups.LastRegroupNodes} nodes in {Groups.LastRegroupMs:F0}ms";
        if (_lapStarted > 0)
            rebuilt += $", {_lapStarted} runs started";
        int most = 0;
        for (int part = 1; part < _partTicks.Length; part++)
        {
            if (_partBytes[part] > _partBytes[most] || (_partBytes[part] == _partBytes[most] && _partTicks[part] > _partTicks[most]))
                most = part;
        }
        double mostMs = _partTicks[most] * 1000.0 / Stopwatch.Frequency;
        if (mostMs >= 5.0 || _partBytes[most] >= 1L << 20)
            rebuilt += $", most in {UpkeepParts[most]} {mostMs:F0}ms {_partBytes[most] / 1024} KB";
        return $"script calls {Phase.LastScriptsMs:F0}ms in {_ranLastFrame} groups{heaviest}, group upkeep {upkeep:F0}ms{paused}{rebuilt}, "
            + $"{Phase.LastAllocatedBytes / 1024} KB made, {_runtimes.Count} running {Groups.NodeCount} nodes";
    }

    private double Pass(ReadOnlySpan<ScriptGroupRuntime> runtimes, double now, float delta)
    {
        double spent = 0;

        bool progress = _due.Count > 0;
        while (progress)
        {
            progress = false;
            foreach (var runtime in _due)
            {
                if (!runtime.CanRun || !runtime.TryTakeDue())
                    continue;
                spent += Run(runtime, runtime.Dequeue());
                progress = true;
            }
        }

        var updaters = _updaters.Items;
        if (updaters.Length > 0)
        {
            _tick = new FrameTick(delta);
            foreach (var runtime in updaters)
            {
                if (runtime.CanRun && !runtime.Group.IsPaused && !runtime.Held)
                    spent += Run(runtime, _raiseTick);
            }
        }

        // after all updates so a condition an update flipped is seen the same frame
        foreach (var runtime in _watchers.Items)
        {
            if (runtime.CanRun && !runtime.Group.IsPaused && !runtime.Held)
                spent += Run(runtime, RaiseCheck);
        }

        // paused drives hold their field where they last put it
        foreach (var runtime in _drivers.Items)
        {
            if (!runtime.CanRun || runtime.Group.IsPaused)
                continue;
            if (!runtime.Runner.DrivesCurrent)
                spent += Run(runtime, static runner => runner.RunDrives());
            if (runtime.CanRun)
            {
                Mark();
                runtime.ApplyDrives(now);
                Charge(PartDrives);
            }
        }

        foreach (var runtime in runtimes)
        {
            if (runtime.CanRun && !runtime.Group.IsPaused && runtime.DisplaysDue(now))
                spent += Refresh(runtime, now);
        }
        return spent;
    }

    // run immediately outside frame passes for work such as saving, with normal call accounting.
    // never nest this inside a running call or a save can re-enter an active module - xlinka
    internal void RunNow(ScriptGroupRuntime runtime, Func<ScriptRunner, ScriptCallResult> call)
    {
        if (runtime.CanRun && _inCall == 0)
            Run(runtime, call);
    }

    private int _inCall;

    private double Run(ScriptGroupRuntime runtime, Func<ScriptRunner, ScriptCallResult> call)
    {
        // a graph riding on someone whose role has Run their scripts off sits still, its events are dropped not queued
        if (_world.DataModelPermissions?.AllowsScriptsFor(runtime.Group) == false)
            return 0;
        long before = Stopwatch.GetTimestamp();
        long pausedBefore = GC.GetTotalPauseDuration().Ticks;
        var context = runtime.Runner.Context;
        context.BeginCall();
        // one writer scope per call, not per node call inside it
        bool entered = context.EnterWholeCall(out var mark);
        ScriptCallResult result;
        _inCall++;
        try
        {
            result = call(runtime.Runner);
        }
        finally
        {
            _inCall--;
            ScriptContext.LeaveWholeCall(entered, mark);
        }
        context.EndCall();
        context.RunOwnDestroy();
        double ms = (Stopwatch.GetTimestamp() - before) * 1000.0 / Stopwatch.Frequency;
        // a collection stops every thread, whichever graph was mid call got the whole pause and its name in the
        // heavy frame line. the pause is on the world line already (gc paused) - xlinka
        if (ms >= 1.0)
            ms -= System.Math.Clamp((GC.GetTotalPauseDuration().Ticks - pausedBefore) / (double)TimeSpan.TicksPerMillisecond, 0.0, ms);

        runtime.FrameMs += ms;
        runtime.Stats.Record(ms, result.FuelUsed, result.Status);
        Phase.Call(result.FuelUsed);
        if (ms >= WarnCallMs)
            context.Warn(ScriptWarning.SlowCall, $"one call took {ms:0} ms");

        if (runtime.Runner.Stopped)
            runtime.Group.RuntimeStopped(runtime, result.Message ?? "stopped");
        else if (result.Status is ScriptCallStatus.Trap or ScriptCallStatus.OutOfFuel or ScriptCallStatus.OutOfTime)
            runtime.RecordFault(_world.Time.TotalTime, result);
        return ms;
    }

    // counts toward frame time. errors show on the Displays, not against the script
    private double Refresh(ScriptGroupRuntime runtime, double now)
    {
        long before = Stopwatch.GetTimestamp();
        runtime.PublishDisplays(now);
        double ms = (Stopwatch.GetTimestamp() - before) * 1000.0 / Stopwatch.Frequency;

        runtime.FrameMs += ms;
        runtime.Stats.Record(ms, 0, ScriptCallStatus.Ok, call: false);
        if (runtime.Runner.Stopped)
            runtime.Group.RuntimeStopped(runtime, "stopped");
        return ms;
    }

    private ReadOnlySpan<ScriptGroupRuntime> Snapshot()
    {
        if (_snapshotDirty)
        {
            _snapshotDirty = false;
            _snapshot.Refill(_runtimes);
            _updaters.Refill(_runtimes);
            _watchers.Refill(_runtimes);
            _drivers.Refill(_runtimes);
        }
        return _snapshot.Items;
    }
}
