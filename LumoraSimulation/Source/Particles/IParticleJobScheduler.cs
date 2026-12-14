// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading;

namespace Lumora.Simulation.Particles;

// inline on the calling thread by default, swap in a parallel scheduler with a trusted pool
// chunks are disjoint index ranges so no module needs a lock, see the threading contract on ParticleSimModule
public interface IParticleJobScheduler
{
    // runs job once per index in [0, jobCount), returns when all are done
    void Schedule(Action<int> job, int jobCount);
}

public sealed class InlineJobScheduler : IParticleJobScheduler
{
    public static readonly InlineJobScheduler Instance = new();

    public void Schedule(Action<int> job, int jobCount)
    {
        for (int i = 0; i < jobCount; i++)
            job(i);
    }
}

// Pool ChunkFans to avoid Parallel.For allocations. Concurrent simulations borrow separate fans; small systems stay inline to avoid dispatch overhead. - xlinka
public sealed class ParallelJobScheduler : IParticleJobScheduler
{
    public static readonly ParallelJobScheduler Instance = new();

    private readonly Stack<ChunkFan> _idle = new();

    public void Schedule(Action<int> job, int jobCount)
    {
        if (jobCount <= 1 || Environment.ProcessorCount == 1)
        {
            for (int i = 0; i < jobCount; i++)
                job(i);
            return;
        }

        ChunkFan? fan = null;
        lock (_idle)
        {
            if (_idle.Count > 0)
                fan = _idle.Pop();
        }
        fan ??= new ChunkFan();
        try
        {
            fan.Run(job, jobCount);
        }
        finally
        {
            lock (_idle)
                _idle.Push(fan);
        }
    }
}

// caller drains too so a busy pool doesnt stop the step, count workers in before looking and dont reuse the fan till they all leave - xlinka
// a late worker joins the current open run or leaves, never let it see a half-filled run, fiddly as shit - xlinka
internal sealed class ChunkFan : IThreadPoolWorkItem
{
    private readonly object _completion = new();
    private Action<int>? _job;
    private int _next, _count, _active, _open, _queued;
    private Exception? _failure;

    public void Run(Action<int> job, int count)
    {
        WaitForActive();
        _job = job;
        _count = count;
        _failure = null;
        Volatile.Write(ref _next, -1);
        Volatile.Write(ref _open, 1);

        int workers = System.Math.Min(count - 1, Environment.ProcessorCount - 1) - Volatile.Read(ref _queued);
        for (int i = 0; i < workers; i++)
        {
            Interlocked.Increment(ref _queued);
            try
            {
                // chunks only touch their own range, no world-thread state goes anywhere near them
                ThreadPool.UnsafeQueueUserWorkItem(this, preferLocal: false);
            }
            catch (Exception ex)
            {
                Interlocked.Decrement(ref _queued);
                Interlocked.CompareExchange(ref _failure, ex, null);
            }
        }

        Drain();
        Interlocked.Exchange(ref _open, 0);
        WaitForActive();
        _job = null;
        var failure = _failure;
        _failure = null;
        if (failure != null)
            throw new AggregateException("Particle chunk failed.", failure);
    }

    // the tail usually trails the caller's last chunk by a few microseconds, spin briefly then park
    private void WaitForActive()
    {
        var spin = new SpinWait();
        while (Volatile.Read(ref _active) != 0 && !spin.NextSpinWillYield)
            spin.SpinOnce();
        lock (_completion)
        {
            while (Volatile.Read(ref _active) != 0)
                Monitor.Wait(_completion);
        }
    }

    void IThreadPoolWorkItem.Execute()
    {
        Interlocked.Increment(ref _active);
        Interlocked.Decrement(ref _queued);
        try
        {
            if (Volatile.Read(ref _open) != 0)
                Drain();
        }
        finally
        {
            if (Interlocked.Decrement(ref _active) == 0)
            {
                lock (_completion)
                    Monitor.PulseAll(_completion);
            }
        }
    }

    private void Drain()
    {
        var job = _job;
        if (job == null)
            return;
        int index;
        while ((index = Interlocked.Increment(ref _next)) < _count)
        {
            try
            {
                job(index);
            }
            catch (Exception ex)
            {
                Interlocked.CompareExchange(ref _failure, ex, null);
            }
        }
    }
}
