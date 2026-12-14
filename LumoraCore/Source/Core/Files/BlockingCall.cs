// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Lumora.Core.Files;

// isolate uncancellable file calls on dedicated threads and cap outstanding calls per location
// a timeout releases the caller while the blocked thread finishes independently - xlinka
public static class BlockingCall
{
    public readonly struct Outcome<T>
    {
        public readonly bool Answered;
        public readonly T? Value;
        public readonly Exception? Error;

        public Outcome(bool answered, T? value, Exception? error)
        {
            Answered = answered;
            Value = value;
            Error = error;
        }
    }

    private const int MaxStuckPerPlace = 2;

    private static readonly Dictionary<string, int> Stuck = new(StringComparer.OrdinalIgnoreCase);

    public static Task<Outcome<T>> Run<T>(string place, TimeSpan timeout, Func<T> call)
    {
        var done = new TaskCompletionSource<Outcome<T>>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (Stuck)
        {
            if (Stuck.TryGetValue(place, out int stuck) && stuck >= MaxStuckPerPlace)
            {
                done.TrySetResult(new Outcome<T>(false, default, null));
                return done.Task;
            }
        }

        bool timedOut = false;
        var gate = new object();
        var thread = new Thread(() =>
        {
            try
            {
                done.TrySetResult(new Outcome<T>(true, call(), null));
            }
            catch (Exception ex)
            {
                done.TrySetResult(new Outcome<T>(true, default, ex));
            }
            lock (gate)
            {
                if (timedOut)
                    Release(place);
                timedOut = false;
            }
        })
        {
            IsBackground = true,
            Name = "File call",
        };
        thread.Start();

        var timer = new Timer(_ =>
        {
            lock (gate)
            {
                if (done.TrySetResult(new Outcome<T>(false, default, null)))
                {
                    timedOut = true;
                    Hold(place);
                }
            }
        });
        timer.Change(timeout, Timeout.InfiniteTimeSpan);
        _ = done.Task.ContinueWith(_ => timer.Dispose(), TaskScheduler.Default);
        return done.Task;
    }

    private static void Hold(string place)
    {
        lock (Stuck)
            Stuck[place] = Stuck.TryGetValue(place, out int count) ? count + 1 : 1;
    }

    public static int StuckAt(string place)
    {
        lock (Stuck)
            return Stuck.TryGetValue(place, out int count) ? count : 0;
    }

    private static void Release(string place)
    {
        lock (Stuck)
        {
            if (!Stuck.TryGetValue(place, out int count) || count <= 1)
                Stuck.Remove(place);
            else
                Stuck[place] = count - 1;
        }
    }
}
