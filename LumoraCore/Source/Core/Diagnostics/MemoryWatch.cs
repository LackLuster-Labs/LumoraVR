// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading;
using System.Threading.Tasks;

namespace Lumora.Core;

// private bytes can include device allocations and must not be treated as resident RAM
// sample process counters off-frame because collection can be expensive - xlinka
public static class MemoryWatch
{
    private const long IntervalMs = 10000;
    private const long TrendMs = 30 * 60 * 1000;
    private const long Step = 1024L << 20;

    private static long _nextAt;
    private static long _nextTrendAt;
    private static long _lastPrivate = -1;
    private static int _sampling;
    private static long _videoBytes;
    private static long _cardBytes;
    private static long _videoTotal;
    private static long _pipelines;
    private static long _shaders;

    // everything the renderer has allocated including its upload buffers in system memory, and how much the card has
    // zero until known, and the total stays zero where the driver cant be asked
    public static long VideoBytes => Volatile.Read(ref _videoBytes);
    public static long VideoTotalBytes => Volatile.Read(ref _videoTotal);

    // only what sits on the graphics card, its textures and buffers. the whole allocation till the renderer has told
    // the two apart -xlinka
    public static long CardBytes
    {
        get
        {
            long card = Volatile.Read(ref _cardBytes);
            return card > 0 ? card : Volatile.Read(ref _videoBytes);
        }
    }

    public static void NoteVideoTotal(long bytes) => Volatile.Write(ref _videoTotal, bytes);

    public static void NoteCard(long bytes) => Volatile.Write(ref _cardBytes, bytes);

    // any thread, the renderers count as of its last read, every couple of seconds
    public static long PipelinesCompiled => Volatile.Read(ref _pipelines);

    // only the platform layer can ask the renderer, zero until it has
    public static void NoteRenderer(long videoBytes, long pipelinesCompiled, long shadersHeld)
    {
        Volatile.Write(ref _videoBytes, videoBytes);
        Volatile.Write(ref _pipelines, pipelinesCompiled);
        Volatile.Write(ref _shaders, shadersHeld);
    }

    public static void Tick()
    {
        long now = Environment.TickCount64;
        if (now < _nextAt)
            return;
        _nextAt = now + IntervalMs;
        if (Interlocked.Exchange(ref _sampling, 1) == 0)
            _ = Task.Run(Sample);
    }

    private static void Sample()
    {
        try
        {
            // the Process class asks Windows for every process and thread on the machine to fill these three -xlinka
            if (!OwnProcessMemory.TryRead(out long working, out long total, out _, out long peak))
            {
                using var process = System.Diagnostics.Process.GetCurrentProcess();
                total = process.PrivateMemorySize64;
                working = process.WorkingSet64;
                peak = process.PeakPagedMemorySize64;
            }
            long now = Environment.TickCount64;
            if (_lastPrivate >= 0 && System.Math.Abs(total - _lastPrivate) < Step && now < _nextTrendAt)
                return;
            _nextTrendAt = now + TrendMs;
            string was = _lastPrivate < 0 ? "-" : (_lastPrivate >> 20).ToString();
            _lastPrivate = total;
            var info = GC.GetGCMemoryInfo();
            long inUse = info.HeapSizeBytes - info.FragmentedBytes;
            long video = Volatile.Read(ref _videoBytes);
            long outside = total - info.TotalCommittedBytes - video;
            // a server has no card and compiles nothing, the line keeps to memory - xlinka
            if (Engine.IsDedicatedServer)
            {
                Logging.Logger.Log($"MemoryWatch: {total >> 20} MB private (was {was}, peak {peak >> 20}), {working >> 20} MB in RAM; managed {inUse >> 20} MB in use, "
                    + $"{info.TotalCommittedBytes >> 20} MB committed; {outside >> 20} MB elsewhere" + NativeMemorySplit.Describe(info.TotalCommittedBytes, video));
                return;
            }
            Logging.Logger.Log($"MemoryWatch: {total >> 20} MB private (was {was}, peak {peak >> 20}), {working >> 20} MB in RAM; managed {inUse >> 20} MB in use, "
                + $"{info.TotalCommittedBytes >> 20} MB committed; device {video >> 20} MB; {outside >> 20} MB elsewhere"
                + NativeMemorySplit.Describe(info.TotalCommittedBytes, video)
                + $"; {Volatile.Read(ref _pipelines)} pipelines compiled this run, {Volatile.Read(ref _shaders)} shaders held");
        }
        catch (Exception)
        {
        }
        finally
        {
            Volatile.Write(ref _sampling, 0);
        }
    }
}
