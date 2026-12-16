// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Diagnostics;
using System.Threading;

namespace Lumora.Core.Logging;

// report from outside the frame because a permanently stuck frame never reaches slow-frame logging - xlinka
public static class MainThreadWatch
{
    private const double StuckSeconds = 15.0;

    // seconds into a stall to sample where the thread is
    // MaxLooks caps it per run, a heavy load can pass the first mark many times
    // first look at 2 s, a 3 or 4 s freeze on someone elses lock is over before a 5 s look and leaves no stack
    private static readonly double[] LookAtSeconds = { 2.0, 5.0, 15.0, 30.0 };
    private const int MaxLooks = 16;

    private static long _lastBeat;
    private static Thread? _thread;
    private static uint _mainThread;
    private static int _managedThread;
    private static string _stage = "between frame updates";

    // the last window size change the main thread saw. a frame that never finishes right after one reads differently
    // from one that stalls on its own - xlinka
    private static long _resizedAt;
    private static long _resizedSize;

    public static string Stage => Volatile.Read(ref _stage);

    // what the render thread is stuck on, asked from the watch thread. null where the engine can't say
    public static Func<string?>? RenderThreadWait { get; set; }

    private static string RenderWait()
    {
        try
        {
            return RenderThreadWait?.Invoke() is { } wait ? $"; render thread: {wait}" : string.Empty;
        }
        catch (Exception ex)
        {
            return $"; render thread: no answer ({ex.GetType().Name})";
        }
    }

    public static void NoteWindowResize(int width, int height)
    {
        Volatile.Write(ref _resizedSize, ((long)width << 32) | (uint)height);
        Volatile.Write(ref _resizedAt, Stopwatch.GetTimestamp());
    }

    private static string LastResize()
    {
        long at = Volatile.Read(ref _resizedAt);
        if (at == 0)
            return string.Empty;
        long size = Volatile.Read(ref _resizedSize);
        string shape = $"{(int)(size >> 32)}x{(int)(uint)size}";
        double before = (Volatile.Read(ref _lastBeat) - at) / (double)Stopwatch.Frequency;
        if (before <= 0.0)
            return $"; the window went to {shape} inside this frame";
        return before < 30.0 ? $"; the window went to {shape} {before:0.0} s before this frame began" : string.Empty;
    }

    public static void SetStage(string stage)
    {
        if (Environment.CurrentManagedThreadId == Volatile.Read(ref _managedThread))
            Volatile.Write(ref _stage, stage);
    }

    public static Section Enter(string stage)
    {
        if (Environment.CurrentManagedThreadId != Volatile.Read(ref _managedThread))
            return default;
        var previous = Stage;
        SetStage(stage);
        return new Section(previous);
    }

    public readonly struct Section : IDisposable
    {
        private readonly string? _previous;

        internal Section(string previous) => _previous = previous;

        public void Dispose()
        {
            if (_previous != null)
                SetStage(_previous);
        }
    }

    public static void Beat()
    {
        Volatile.Write(ref _lastBeat, Stopwatch.GetTimestamp());
        if (_thread == null)
        {
            Volatile.Write(ref _managedThread, Environment.CurrentManagedThreadId);
            _mainThread = StuckThreadReport.CurrentThreadId();
            _thread = new Thread(Watch) { IsBackground = true, Name = "Main thread watch" };
            _thread.Start();
        }
    }

    private static void Watch()
    {
        bool stuck = false;
        int nextLook = 0;
        int looks = 0;
        while (true)
        {
            Thread.Sleep(1000);
            double silent = Stopwatch.GetElapsedTime(Volatile.Read(ref _lastBeat)).TotalSeconds;
            if (silent < LookAtSeconds[0])
            {
                nextLook = 0;
            }
            else if (nextLook < LookAtSeconds.Length && silent >= LookAtSeconds[nextLook] && looks < MaxLooks)
            {
                nextLook++;
                looks++;
                Logger.Warn($"Stuck frame, {silent:0} s: last main-thread stage: {Stage}{LastResize()}{RenderWait()}");
                StuckThreadReport.Write(_mainThread, silent);
            }
            if (silent >= StuckSeconds)
            {
                if (!stuck)
                    Logger.Warn($"The main thread has not started another frame for {silent:0} s; last stage: {Stage}{RenderWait()}");
                stuck = true;
            }
            else if (stuck)
            {
                Logger.Warn("The main thread is starting frames again");
                stuck = false;
            }
        }
    }
}
