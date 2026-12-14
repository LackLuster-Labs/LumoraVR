// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading;

namespace Lumora.Core.Components;

// Run waits for steps never the pool, a queued worker can sit behind a busy pool for seconds
// the caller closes the batch once every index is claimed and a late worker finds it closed and leaves
// workers count in before looking and the next batch only lays out at zero, so no late worker sees half a batch.
// fiddly as fuck -xlinka
internal sealed class ParticleStepScheduler : IThreadPoolWorkItem
{
    private readonly Action<int> _step;
    private readonly object _completion = new();
    private int _next, _count, _active, _open, _running, _queued;
    private Exception? _failure;

    public ParticleStepScheduler(Action<int> step) => _step = step;

    public void Run(int count)
    {
        if (count <= 0) return;
        if (Interlocked.Exchange(ref _running, 1) != 0)
            throw new InvalidOperationException("A particle batch cannot overlap itself.");
        try
        {
            if (count == 1 || Environment.ProcessorCount == 1)
            {
                for (int i = 0; i < count; i++) _step(i);
                return;
            }
            WaitForActive();
            _count = count;
            _failure = null;
            Volatile.Write(ref _next, -1);
            Volatile.Write(ref _open, 1);
            // queued workers from earlier batches join whichever batch is open when run
            // so those count here and a busy pool doesn't pile up more
            int workers = System.Math.Min(count - 1, Environment.ProcessorCount - 1) - Volatile.Read(ref _queued);
            for (int i = 0; i < workers; i++)
            {
                Interlocked.Increment(ref _queued);
                try
                {
                    // sims touch only their own buffers. unsafe queue so they don't inherit world-thread permissions
                    // or sync context through ExecutionContext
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
            var failure = _failure;
            _failure = null;
            if (failure != null) throw new AggregateException("Particle batch failed.", failure);
        }
        finally { Volatile.Write(ref _running, 0); }
    }

    // most tails finish a few microseconds after the caller's last system. spin briefly before parking the world
    // thread, real wait for longer steps
    private void WaitForActive()
    {
        var spin = new SpinWait();
        while (Volatile.Read(ref _active) != 0 && !spin.NextSpinWillYield) spin.SpinOnce();
        lock (_completion)
            while (Volatile.Read(ref _active) != 0) Monitor.Wait(_completion);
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
                lock (_completion) Monitor.PulseAll(_completion);
        }
    }

    private void Drain()
    {
        int index;
        while ((index = Interlocked.Increment(ref _next)) < _count)
        {
            try { _step(index); }
            catch (Exception ex) { Interlocked.CompareExchange(ref _failure, ex, null); }
        }
    }
}
