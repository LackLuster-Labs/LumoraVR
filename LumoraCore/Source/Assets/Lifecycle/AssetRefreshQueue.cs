// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Assets;

internal sealed class AssetRefreshQueue
{
    private const double BudgetMs = 3.0;

    private static readonly ConditionalWeakTable<World, AssetRefreshQueue> Queues = new();

    private readonly World _world;
    private readonly Queue<Action> _pending = new();
    private readonly Action _pump;
    private bool _scheduled;
    private ulong _frame = ulong.MaxValue;
    private double _spentMs;

    private AssetRefreshQueue(World world)
    {
        _world = world;
        _pump = Pump;
    }

    private static AssetRefreshQueue For(World world) => Queues.GetValue(world, static w => new AssetRefreshQueue(w));

    // queued refresh count for this world, read by the settle gate
    public static int PendingFor(World world)
    {
        if (world == null || !Queues.TryGetValue(world, out var queue))
            return 0;
        lock (queue._pending)
        {
            return queue._pending.Count;
        }
    }

    // world thread only, true when the refresh ran
    public static bool TryRunNow(World world, Action refresh)
    {
        var queue = For(world);
        lock (queue._pending)
        {
            if (queue._pending.Count > 0)
                return false;
        }
        if (!queue.HasShare())
            return false;
        queue.MarkPass();
        queue.RunTimed(refresh);
        return true;
    }

    public static void Enqueue(World world, Action refresh)
    {
        var queue = For(world);
        lock (queue._pending)
        {
            queue._pending.Enqueue(refresh);
            if (queue._scheduled)
                return;
            queue._scheduled = true;
        }
        world.RunSynchronously(queue._pump);
    }

    private bool HasShare()
    {
        ulong frame = _world.Time.UpdateIndex;
        if (frame != _frame)
        {
            _frame = frame;
            _spentMs = 0;
        }
        return _spentMs < BudgetMs;
    }

    private void RunTimed(Action refresh)
    {
        long started = Stopwatch.GetTimestamp();
        var pausedBefore = GC.GetTotalPauseDuration();
        try
        {
            refresh();
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"AssetRefreshQueue: a provider refresh threw: {ex}");
        }
        double ms = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        _spentMs += ms;
        if (ms >= SlowRefreshMs)
            NoteSlow(refresh, ms, (GC.GetTotalPauseDuration() - pausedBefore).TotalMilliseconds);
    }

    // one refresh past the whole budget names its provider, the slow frame line only says the pump - xlinka
    private const double SlowRefreshMs = 50.0;

    // page faults when this pass began, read once a pass not once a refresh. a refresh of a second with no collector in
    // it and tens of thousands of faults is the machine paging, not the provider -xlinka
    private long _faultsAtPass = -1;

    private void MarkPass() => _faultsAtPass = OwnProcessMemory.TryRead(out _, out _, out long faults) ? faults : -1;

    private void NoteSlow(Action refresh, double ms, double pausedMs)
    {
        string who = refresh.Target is Component { Slot: { } slot } component
            ? $"{component.GetType().Name} on '{slot.Name.Value}' under '{slot.Parent?.Name.Value}'"
            : $"{refresh.Method.DeclaringType?.Name}.{refresh.Method.Name}";
        string faulted = _faultsAtPass >= 0 && OwnProcessMemory.TryRead(out _, out _, out long faults)
            ? $", {faults - _faultsAtPass:N0} page faults in this pass"
            : "";
        LumoraLogger.Log($"AssetRefreshQueue: one refresh took {ms:F0} ms, {who} (collector {pausedMs:F0} ms{faulted})");
    }

    private void Pump()
    {
        long started = Stopwatch.GetTimestamp();
        try
        {
            PumpShare(started);
        }
        finally
        {
            Engine.ChargeLoad(started);
        }
    }

    // queued ones also stop at the frame's shared load allowance
    // an edit with nothing queued still runs inline through TryRunNow, whatever a backlog elsewhere spent
    private void PumpShare(long started)
    {
        MarkPass();
        bool first = true;
        while (first || (HasShare() && !Engine.LoadAllowanceSpent(started, Engine.LoadShareAll)))
        {
            first = false;
            Action next;
            lock (_pending)
            {
                if (_pending.Count == 0)
                {
                    _scheduled = false;
                    return;
                }
                next = _pending.Dequeue();
            }
            HasShare();
            RunTimed(next);
        }
        _world.RunOnNextUpdate(_pump);
    }
}
