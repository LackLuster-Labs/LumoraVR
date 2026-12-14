// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading;

namespace Lumora.Audio;

// one thread decodes for every streamed tap, a block per tap per turn, so a long seek in one file holds the others up
// a block at most
// off the thread pool on purpose, an import flooding the pool with reads would starve it and the mixer goes quiet,
// cheers .NET -xlinka
internal static class ClipStreamPump
{
    private static readonly object Gate = new();
    private static readonly List<StreamedClipTap> Taps = new();
    private static readonly AutoResetEvent Signal = new(false);
    private static StreamedClipTap[] _snapshot = Array.Empty<StreamedClipTap>();
    private static bool _changed;
    private static Thread? _thread;

    public static int Count
    {
        get
        {
            lock (Gate)
                return Taps.Count;
        }
    }

    public static void Add(StreamedClipTap tap)
    {
        lock (Gate)
        {
            Taps.Add(tap);
            _changed = true;
            if (_thread == null)
            {
                _thread = new Thread(Run) { IsBackground = true, Name = "Lumora Clip Stream", Priority = ThreadPriority.AboveNormal };
                _thread.Start();
            }
        }
        Signal.Set();
    }

    public static void Wake() => Signal.Set();

    private static void Run()
    {
        while (true)
        {
            var taps = Snapshot();
            bool worked = false;
            bool closed = false;
            for (int i = 0; i < taps.Length; i++)
            {
                var tap = taps[i];
                if (tap.IsClosed)
                {
                    tap.Release();
                    closed = true;
                    continue;
                }
                try
                {
                    worked |= tap.Pump();
                }
                catch (Exception ex)
                {
                    tap.Fail(ex);
                }
            }
            if (closed)
                Sweep();
            if (!worked)
                Signal.WaitOne(taps.Length == 0 ? 1000 : 20);
        }
    }

    private static StreamedClipTap[] Snapshot()
    {
        lock (Gate)
        {
            if (_changed)
            {
                _snapshot = Taps.ToArray();
                _changed = false;
            }
            return _snapshot;
        }
    }

    private static void Sweep()
    {
        lock (Gate)
        {
            Taps.RemoveAll(t => t.IsClosed);
            _changed = true;
        }
    }
}
