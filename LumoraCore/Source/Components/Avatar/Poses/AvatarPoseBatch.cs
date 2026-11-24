// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading;
using Logger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components.Avatar;

// prepare and apply poses in world-thread order with independent numeric solves on workers
// keep nested avatars and their carriers out of the batch cos their transforms depend on each other and racing them is fucked - xlinka
public sealed class AvatarPoseBatch
{
    private static readonly ConditionalWeakTable<World, AvatarPoseBatch> Batches = new();

    // off means every solver solves on the slots in its own update one after another, bones come out the same either way
    public static bool Parallel = true;

    private readonly World _world;
    private readonly List<AvatarIK> _members = new();
    private readonly List<AvatarIK> _joining = new();
    private readonly Dictionary<AvatarIK, Exception?> _done = new(ReferenceEqualityComparer.Instance);
    private readonly List<int> _ordersRun = new();
    private readonly HashSet<UserRoot> _carriers = new(ReferenceEqualityComparer.Instance);
    private readonly SolveQueue _queue = new();
    private AvatarIK[] _wave = Array.Empty<AvatarIK>();
    private ulong _frame = ulong.MaxValue;
    private long _prepareTicks, _solveTicks, _finishTicks;

    private AvatarPoseBatch(World world)
    {
        _world = world;
    }

    public static AvatarPoseBatch? For(World? world)
        => world == null ? null : Batches.GetValue(world, static w => new AvatarPoseBatch(w));

    // this frame so far. Solve is the world thread waiting on the pool, not the solves' own time
    public double LastPrepareMilliseconds => _prepareTicks * 1000.0 / Stopwatch.Frequency;

    public double LastSolveMilliseconds => _solveTicks * 1000.0 / Stopwatch.Frequency;

    public double LastFinishMilliseconds => _finishTicks * 1000.0 / Stopwatch.Frequency;

    public int LastApart { get; private set; }

    public int LastPosed { get; private set; }

    // joins from the next frame, this one it poses itself
    internal void Join(AvatarIK ik)
    {
        if (!_members.Contains(ik) && !_joining.Contains(ik))
            _joining.Add(ik);
    }

    internal void Leave(AvatarIK ik)
    {
        _members.Remove(ik);
        _joining.Remove(ik);
        _done.Remove(ik);
    }

    // true when this frame's batch already posed the caller. a failure from that comes back out here so the update
    // reports it against the right component
    internal bool Took(AvatarIK caller)
    {
        if (_world.IsDisposed || _world.IsDestroyed)
            return false;
        ulong frame = _world.Time?.UpdateIndex ?? 0;
        if (frame != _frame)
        {
            _frame = frame;
            _done.Clear();
            _ordersRun.Clear();
            _prepareTicks = _solveTicks = _finishTicks = 0;
            LastApart = LastPosed = 0;
            _members.AddRange(_joining);
            _joining.Clear();
        }
        if (Claimed(caller))
            return true;
        int order = caller.UpdateOrder;
        if (!Parallel || _world.State != World.WorldState.Running || _ordersRun.Contains(order))
            return false;
        _ordersRun.Add(order);
        Run(order);
        return Claimed(caller);
    }

    private bool Claimed(AvatarIK caller)
    {
        if (!_done.Remove(caller, out var failure))
            return false;
        if (failure != null)
            ExceptionDispatchInfo.Capture(failure).Throw();
        return true;
    }

    // must match what the update loop checks before it calls an update
    private static bool WouldUpdate(AvatarIK ik)
        => !ik.IsDestroyed && ik.IsExecutionAllowed && ik.Enabled.Value && ik.Slot is { IsActive: true };

    private void Run(int order)
    {
        long t0 = Stopwatch.GetTimestamp();
        // a user root hanging under another user's root, and that root, keep their own turns
        _carriers.Clear();
        for (int i = 0; i < _members.Count; i++)
        {
            var root = _members[i].PoseUserRoot;
            var above = root?.Slot?.Parent?.ActiveUserRoot;
            if (above != null && root != null)
            {
                _carriers.Add(above);
                _carriers.Add(root);
            }
        }

        int count = 0;
        _queue.Begin(_world.State == World.WorldState.Running, _members.Count);
        for (int i = 0; i < _members.Count; i++)
        {
            var ik = _members[i];
            if (ik.UpdateOrder != order || !WouldUpdate(ik))
                continue;
            var root = ik.PoseUserRoot;
            if (root != null && _carriers.Contains(root))
                continue;
            bool waiting;
            try
            {
                waiting = ik.Pose(apart: true);
            }
            catch (Exception ex)
            {
                _done[ik] = ex;
                continue;
            }
            _done[ik] = null;
            LastPosed++;
            if (!waiting)
                continue;
            if (count == _wave.Length)
                Array.Resize(ref _wave, System.Math.Max(8, count * 2));
            _wave[count++] = ik;
            // off to the pool now, so it solves while the world thread readies the next ones
            _queue.Add(ik);
        }
        long t1 = Stopwatch.GetTimestamp();
        long waited = 0;

        for (int i = 0; i < count; i++)
        {
            var ik = _wave[i];
            _wave[i] = null!;
            long w0 = Stopwatch.GetTimestamp();
            _queue.WaitFor(i);
            waited += Stopwatch.GetTimestamp() - w0;
            Exception? failure;
            try
            {
                failure = ik.FinishPose();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            if (failure != null)
                Logger.Error($"AvatarPoseBatch: a solve away from the slots failed on '{ik.Slot?.SlotName.Value}', it solves on the slots from now on - {failure.Message}");
            else
            {
                LastApart++;
            }
        }
        _queue.End();
        long t3 = Stopwatch.GetTimestamp();
        _prepareTicks += t1 - t0;
        _solveTicks += waited;
        _finishTicks += t3 - t1 - waited;
    }

    // Workers take ready solves; the world thread finishes untaken work and waits only for its current solve. Stale rounds are ignored.
    private sealed class SolveQueue : IThreadPoolWorkItem
    {
        private AvatarIK?[] _items = new AvatarIK?[8];
        private int[] _done = new int[8];
        // round << 32 | next index to take
        private long _cursor;
        private int _round;
        private int _published;
        private int _inFlight;
        private bool _pool;

        // sized for the whole round up front, a worker writes its done mark into the array it saw so never resize mid round
        public void Begin(bool pool, int most)
        {
            if (_items.Length < most)
            {
                _items = new AvatarIK?[System.Math.Max(most, _items.Length * 2)];
                _done = new int[_items.Length];
            }
            _round++;
            _published = 0;
            _pool = pool && Environment.ProcessorCount > 1;
            Volatile.Write(ref _cursor, (long)_round << 32);
        }

        public void Add(AvatarIK ik)
        {
            int i = _published;
            _items[i] = ik;
            _done[i] = 0;
            Volatile.Write(ref _published, i + 1);
            if (!_pool)
                return;
            // the newest one stays for the world thread, it finishes in order and gets to it last anyway. a world with
            // one body woke a worker every frame for a solve the world thread then sat spinning on, slower than just
            // doing it -xlinka
            int untaken = i + 1 - (int)Volatile.Read(ref _cursor) - 1;
            if (Volatile.Read(ref _inFlight) < System.Math.Min(Environment.ProcessorCount - 1, untaken))
            {
                Interlocked.Increment(ref _inFlight);
                try
                {
                    // the solves touch only their own solver and pose so no world-thread context goes with them
                    ThreadPool.UnsafeQueueUserWorkItem(this, preferLocal: false);
                }
                catch
                {
                    Interlocked.Decrement(ref _inFlight);
                }
            }
        }

        private bool TryTake(int round, out int index)
        {
            while (true)
            {
                long cursor = Volatile.Read(ref _cursor);
                index = (int)cursor;
                if ((int)(cursor >> 32) != round || index >= Volatile.Read(ref _published))
                    return false;
                if (Interlocked.CompareExchange(ref _cursor, cursor + 1, cursor) == cursor)
                    return true;
            }
        }

        private void Solve(int index)
        {
            try
            {
                _items[index]?.SolveApart();
            }
            catch
            {
                // the solver keeps its own failure and the finish reports it, nothing escapes a pool thread ever
            }
            finally
            {
                Volatile.Write(ref _done[index], 1);
            }
        }

        void IThreadPoolWorkItem.Execute()
        {
            try
            {
                int round = (int)(Volatile.Read(ref _cursor) >> 32);
                while (TryTake(round, out int index))
                    Solve(index);
            }
            finally
            {
                Interlocked.Decrement(ref _inFlight);
            }
        }

        // world thread
        public void WaitFor(int index)
        {
            if (Volatile.Read(ref _done[index]) != 0)
                return;
            while (Volatile.Read(ref _done[index]) == 0 && TryTake(_round, out int next))
                Solve(next);
            var spin = new SpinWait();
            while (Volatile.Read(ref _done[index]) == 0)
                spin.SpinOnce(sleep1Threshold: -1);
        }

        public void End()
        {
            Array.Clear(_items, 0, _published);
        }
    }
}
