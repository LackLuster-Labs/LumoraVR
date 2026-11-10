// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading;

namespace Lumora.Audio;

// own thread for platform audio calls that can sit on the drivers lock. the bloody driver holds that lock the whole
// time it reopens a device after a plug or a default change, seconds of it, and a frame stuck behind it just freezes
// jobs run in the order posted and the tick runs between them every TickMs -xlinka
public sealed class AudioPlatformLane : IDisposable
{
    public const double SlowMs = 250.0;

    private readonly ConcurrentQueue<Action> _jobs = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly Thread _thread;
    private readonly int _tickMs;
    private volatile Action? _tick;
    private volatile bool _stopping;
    private long _busySince;

    public AudioPlatformLane(string name, int tickMs)
    {
        _tickMs = Math.Max(1, tickMs);
        _thread = new Thread(Loop) { IsBackground = true, Name = name, Priority = ThreadPriority.AboveNormal };
        _thread.Start();
    }

    // one poll between jobs, null for none
    public Action? Tick
    {
        get => _tick;
        set
        {
            _tick = value;
            _wake.Set();
        }
    }

    public bool OnLane => ReferenceEquals(Thread.CurrentThread, _thread);

    // how long the call on the lane right now has been going, 0 when idle. any thread
    public double BusyMs
    {
        get
        {
            long since = Volatile.Read(ref _busySince);
            return since == 0 ? 0.0 : (Stopwatch.GetTimestamp() - since) * 1000.0 / Stopwatch.Frequency;
        }
    }

    public int Queued => _jobs.Count;

    // a call over SlowMs, with how long it took. on the lane
    public event Action<double>? Slow;

    public event Action<Exception>? Failed;

    public void Post(Action job)
    {
        if (job == null || _stopping)
            return;
        _jobs.Enqueue(job);
        _wake.Set();
    }

    private void Loop()
    {
        while (!_stopping)
        {
            while (!_stopping && _jobs.TryDequeue(out var job))
                Run(job);
            var tick = _tick;
            if (tick != null && !_stopping)
                Run(tick);
            _wake.WaitOne(tick != null ? _tickMs : Timeout.Infinite);
        }
    }

    private void Run(Action work)
    {
        long started = Stopwatch.GetTimestamp();
        Volatile.Write(ref _busySince, started);
        try
        {
            work();
        }
        catch (Exception ex)
        {
            Failed?.Invoke(ex);
        }
        finally
        {
            Volatile.Write(ref _busySince, 0);
        }
        double ms = (Stopwatch.GetTimestamp() - started) * 1000.0 / Stopwatch.Frequency;
        if (ms >= SlowMs)
        {
            try { Slow?.Invoke(ms); }
            catch (Exception) { }
        }
    }

    public void Dispose()
    {
        _stopping = true;
        _wake.Set();
    }
}
