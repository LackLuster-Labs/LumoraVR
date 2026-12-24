// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Physics;

// build large collision trees on low-priority workers and cache results to avoid blocking rendering - xlinka
public static class ShapeBuildQueue
{
    // under this many points a build is quicker than looking it up on disk
    public const int CacheFromPoints = 3072;
    // and only builds that took this long are worth a file
    public const double CacheFromMs = 2.0;

    private static IShapeBuildBackend? _backend;
    private static readonly BlockingCollection<ShapeBuildJob> _queue = new(new ConcurrentQueue<ShapeBuildJob>());
    private static readonly object _startGate = new();
    private static bool _started;
    private static volatile bool _closed;
    private static int _inside;
    private static int _queued;

    public static int Workers { get; } = System.Math.Clamp(Environment.ProcessorCount / 4, 1, 3);

    public static bool Available => Volatile.Read(ref _backend) != null && !_closed;

    public static IShapeBuildBackend? Backend => Volatile.Read(ref _backend);

    public static int Pending => Volatile.Read(ref _queued);

    // counts since start
    public static long Built => Interlocked.Read(ref _built);
    public static long Loaded => Interlocked.Read(ref _loaded);
    public static long Stored => Interlocked.Read(ref _stored);
    private static long _built;
    private static long _loaded;
    private static long _stored;

    // since the queue last ran dry, one log line per burst like a world load
    private static long _burstBuilt;
    private static long _burstLoaded;
    private static long _burstStored;
    private static long _burstLongestTicks;

    public static void Use(IShapeBuildBackend? backend)
    {
        Volatile.Write(ref _backend, backend);
    }

    // main thread. prepare runs on a worker and turns the collider's captured inputs into what the engine builds,
    // ready is held before the job can run so a quick build can't finish unseen
    public static ShapeBuildJob Start(Func<ShapeBuildData?> prepare, Action ready)
    {
        var job = new ShapeBuildJob(prepare);
        job.Hold(ready);
        EnsureWorkers();
        Interlocked.Increment(ref _queued);
        try
        {
            _queue.Add(job);
        }
        catch (InvalidOperationException)
        {
            Interlocked.Decrement(ref _queued);
        }
        return job;
    }

    // engine going away. nothing calls it after this returns, calls already under way get up to wait to finish
    public static void Close(TimeSpan wait)
    {
        if (_closed)
            return;
        _closed = true;
        var watch = Stopwatch.StartNew();
        while (Volatile.Read(ref _inside) > 0 && watch.Elapsed < wait)
            Thread.Sleep(1);
        if (Volatile.Read(ref _inside) > 0)
            LumoraLogger.Warn($"ShapeBuildQueue: {Volatile.Read(ref _inside)} shape build(s) still in the engine at shutdown");
    }

    private static bool Enter()
    {
        Interlocked.Increment(ref _inside);
        if (!_closed)
            return true;
        Interlocked.Decrement(ref _inside);
        return false;
    }

    private static void Leave() => Interlocked.Decrement(ref _inside);

    // any thread, a ticket nobody will hand over
    public static void FreeTicket(long ticket)
    {
        var backend = Volatile.Read(ref _backend);
        if (backend == null || ticket == 0 || !Enter())
            return;
        try
        {
            backend.Free(ticket);
        }
        finally
        {
            Leave();
        }
    }

    // start-up warm-up thread. a thread start waits until the new thread runs, and a low-priority one on a machine busy
    // with an avatar arriving held the frame up to 750 ms at that avatar's first mesh collider -xlinka
    public static void Prestart() => EnsureWorkers();

    private static void EnsureWorkers()
    {
        if (Volatile.Read(ref _started))
            return;
        lock (_startGate)
        {
            if (_started)
                return;
            for (int i = 0; i < Workers; i++)
            {
                var thread = new Thread(Work)
                {
                    IsBackground = true,
                    Name = "Collider shapes " + (i + 1),
                    Priority = ThreadPriority.BelowNormal,
                };
                thread.Start();
            }
            Volatile.Write(ref _started, true);
        }
    }

    private static void Work()
    {
        foreach (var job in _queue.GetConsumingEnumerable())
        {
            Interlocked.Decrement(ref _queued);
            job.Run(Volatile.Read(ref _backend));
            if (Volatile.Read(ref _queued) == 0)
                ReportBurst();
        }
    }

    private static void ReportBurst()
    {
        long built = Interlocked.Exchange(ref _burstBuilt, 0);
        long loaded = Interlocked.Exchange(ref _burstLoaded, 0);
        long stored = Interlocked.Exchange(ref _burstStored, 0);
        long longest = Interlocked.Exchange(ref _burstLongestTicks, 0);
        if (built + loaded == 0)
            return;
        double ms = longest * 1000.0 / Stopwatch.Frequency;
        LumoraLogger.Log($"ColliderShapes: {built} built off the main thread ({stored} kept in the shape cache), {loaded} loaded from it, longest build {ms:0} ms");
    }

    private static void NoteBuild(long ticks)
    {
        Interlocked.Increment(ref _built);
        Interlocked.Increment(ref _burstBuilt);
        long seen;
        while ((seen = Interlocked.Read(ref _burstLongestTicks)) < ticks
            && Interlocked.CompareExchange(ref _burstLongestTicks, ticks, seen) != seen)
        {
        }
    }

    // worker. the cache first, a build only on a miss, and the ticket straight from whichever bytes there are
    internal static long Produce(IShapeBuildBackend backend, ShapeBuildData data, Func<bool> dropped)
    {
        if (!Enter())
            return 0;
        try
        {
            string tag = backend.Tag;
            bool cacheable = data.Lasting && (data.Kind == ShapeBuildKind.Field ? data.Width * data.Depth : data.Count) >= CacheFromPoints;
            string? key = cacheable ? ShapeBuildCache.KeyOf(tag, data) : null;
            if (key != null && ShapeBuildCache.Read(key, data.Kind) is { } cached)
            {
                if (dropped())
                    return 0;
                long fromCache = backend.Load(cached);
                if (fromCache != 0)
                {
                    Interlocked.Increment(ref _loaded);
                    Interlocked.Increment(ref _burstLoaded);
                    return fromCache;
                }
                ShapeBuildCache.Forget(key);
            }

            long started = Stopwatch.GetTimestamp();
            var bytes = backend.Build(data);
            long took = Stopwatch.GetTimestamp() - started;
            double ms = took * 1000.0 / Stopwatch.Frequency;
            if (bytes == null || bytes.Length == 0)
                return 0;
            NoteBuild(took);
            if (key != null && ms >= CacheFromMs && ShapeBuildCache.Write(key, data.Kind, bytes))
            {
                Interlocked.Increment(ref _stored);
                Interlocked.Increment(ref _burstStored);
            }
            if (dropped())
                return 0;
            return backend.Load(bytes);
        }
        finally
        {
            Leave();
        }
    }
}
