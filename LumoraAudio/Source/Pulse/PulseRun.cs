// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading;

namespace Lumora.Audio.Pulse;

internal sealed class PulseRun
{
    private Thread? _thread;
    private volatile bool _stopping;
    private volatile bool _finished;

    public bool Stopping => _stopping;

    public bool Finished => _finished;

    public Func<bool> StopRequested => () => _stopping;

    public void Begin(Action body, string name)
    {
        _thread = new Thread(() =>
        {
            try
            {
                body();
            }
            finally
            {
                _finished = true;
            }
        })
        { IsBackground = true, Name = name };
        _thread.Start();
    }

    // a run still going after a second is left to finish on its own, it touches nothing shared
    public void End()
    {
        _stopping = true;
        var thread = _thread;
        if (thread != null && thread != Thread.CurrentThread)
            thread.Join(1000);
    }
}
