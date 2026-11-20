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

    public static void Beat()
    {
        Volatile.Write(ref _lastBeat, Stopwatch.GetTimestamp());
        if (_thread == null)
        {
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
                StuckThreadReport.Write(_mainThread, silent);
            }
            if (silent >= StuckSeconds)
            {
                if (!stuck)
                    Logger.Warn($"The main thread has not finished a frame for {silent:0} s");
                stuck = true;
            }
            else if (stuck)
            {
                Logger.Warn("The main thread is finishing frames again");
                stuck = false;
            }
        }
    }
}
