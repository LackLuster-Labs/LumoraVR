// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading;

namespace Lumora.Core.Components;

// a system only goes in once its own parameters are pushed, a full stream says no and the caller batches it the old way
// workers count in before looking and Open waits till theyre all out, or one claims from a half laid stream - xlinka
internal sealed class ParticleStepStream : IThreadPoolWorkItem
{
    private readonly Action<ParticleSystem> _step;
    private readonly object _completion = new();
    private ParticleSystem?[] _items = new ParticleSystem?[64];
    private int _published, _next, _active, _queued, _open;
    private bool _laidOut;
    private Exception? _failure;

    public ParticleStepStream(Action<ParticleSystem> step) => _step = step;

    public bool IsOpen => _laidOut;

    // waits out every worker before growing the array, one still draining would be reading the old one - xlinka
    public void Open(int capacity)
    {
        WaitForActive();
        if (_items.Length < capacity)
            _items = new ParticleSystem?[System.Math.Max(capacity, _items.Length * 2)];
        _failure = null;
        Volatile.Write(ref _published, 0);
        Volatile.Write(ref _next, 0);
        _laidOut = true;
        Volatile.Write(ref _open, 1);
    }

    public bool Offer(ParticleSystem system)
    {
        int at = _published;
        if (!_laidOut || at >= _items.Length)
            return false;
        _items[at] = system;
        Volatile.Write(ref _published, at + 1);
        int helpers = Environment.ProcessorCount - 1;
        if (Volatile.Read(ref _queued) + Volatile.Read(ref _active) < helpers)
        {
            Interlocked.Increment(ref _queued);
            try
            {
                // sims touch their own buffers only, unsafe queue so no world-thread permissions get inherited - xlinka
                ThreadPool.UnsafeQueueUserWorkItem(this, preferLocal: false);
            }
            catch (Exception ex)
            {
                Interlocked.Decrement(ref _queued);
                Interlocked.CompareExchange(ref _failure, ex, null);
            }
        }
        return true;
    }

    public void Finish()
    {
        if (!_laidOut)
            return;
        Drain();
        Interlocked.Exchange(ref _open, 0);
        WaitForActive();
        Array.Clear(_items, 0, System.Math.Min(_published, _items.Length));
        _laidOut = false;
        var failure = _failure;
        _failure = null;
        if (failure != null)
            throw new AggregateException("Particle stream failed.", failure);
    }

    public void Abandon()
    {
        if (!_laidOut)
            return;
        Interlocked.Exchange(ref _open, 0);
        WaitForActive();
        Array.Clear(_items, 0, System.Math.Min(_published, _items.Length));
        _laidOut = false;
        _failure = null;
    }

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
            // spin a bit before leaving, the world thread hands the next one over a few microseconds later - xlinka
            var spin = new SpinWait();
            while (Volatile.Read(ref _open) != 0)
            {
                if (Drain())
                {
                    spin = new SpinWait();
                    continue;
                }
                if (spin.NextSpinWillYield)
                    break;
                spin.SpinOnce();
            }
        }
        finally
        {
            if (Interlocked.Decrement(ref _active) == 0)
                lock (_completion) Monitor.PulseAll(_completion);
        }
    }

    private bool Drain()
    {
        bool any = false;
        while (true)
        {
            int at = Volatile.Read(ref _next);
            if (at >= Volatile.Read(ref _published))
                return any;
            if (Interlocked.CompareExchange(ref _next, at + 1, at) != at)
                continue;
            any = true;
            var system = _items[at];
            if (system == null)
                continue;
            try { _step(system); }
            catch (Exception ex) { Interlocked.CompareExchange(ref _failure, ex, null); }
        }
    }
}
