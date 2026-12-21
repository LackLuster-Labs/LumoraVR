// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.InteropServices;
using System.Threading;

namespace Lumora.Server.Host;

// Ctrl+C, SIGTERM, SIGHUP and SIGQUIT ask for a clean stop, the main thread picks it up next frame. a second ask within
// a few seconds means now. on Windows these are Ctrl+C, Ctrl+Break, the console closing (SIGHUP) and the machine
// shutting down (SIGTERM) - xlinka
public sealed class StopSignals : IDisposable
{
    public static readonly TimeSpan SecondAsk = TimeSpan.FromSeconds(3);
    // Windows gives a closing console about five seconds - xlinka
    public static readonly TimeSpan CloseGrace = TimeSpan.FromSeconds(4.5);

    private readonly ManualResetEventSlim _stopped = new(false);

    private readonly PosixSignalRegistration?[] _registrations;
    private readonly Action<int> _force;
    private long _firstAskTicks;
    private int _asked;

    // set from a signal thread, read on the main thread - xlinka
    public bool StopWanted => Volatile.Read(ref _asked) > 0;
    public string? Signal { get; private set; }

    public StopSignals(Action<int> force)
    {
        _force = force;
        _registrations = new[]
        {
            TryRegister(PosixSignal.SIGINT),
            TryRegister(PosixSignal.SIGTERM),
            TryRegister(PosixSignal.SIGQUIT),
            TryRegister(PosixSignal.SIGHUP),
        };
    }

    private PosixSignalRegistration? TryRegister(PosixSignal signal)
    {
        try
        {
            return PosixSignalRegistration.Create(signal, OnSignal);
        }
        catch (Exception)
        {
            return null;
        }
    }

    public int Registered
    {
        get
        {
            int n = 0;
            foreach (var registration in _registrations)
            {
                if (registration != null)
                    n++;
            }
            return n;
        }
    }

    private void OnSignal(PosixSignalContext context)
    {
        context.Cancel = true;
        Ask(context.Signal.ToString());
        // a closing console or a shutting down machine ends the process the moment this returns, so it holds on while
        // the stop runs - xlinka
        if (OperatingSystem.IsWindows() && context.Signal is PosixSignal.SIGHUP or PosixSignal.SIGTERM)
            _stopped.Wait(CloseGrace);
    }

    // the stop is done, a held close can let go - xlinka
    public void Stopped() => _stopped.Set();

    // the console's own Ctrl+C comes through here too - xlinka
    public void Ask(string from)
    {
        long now = DateTime.UtcNow.Ticks;
        if (Interlocked.Increment(ref _asked) == 1)
        {
            Signal = from;
            Interlocked.Exchange(ref _firstAskTicks, now);
            return;
        }
        if (now - Interlocked.Read(ref _firstAskTicks) <= SecondAsk.Ticks)
            _force(ExitCodes.Failure);
    }

    public void Dispose()
    {
        foreach (var registration in _registrations)
            registration?.Dispose();
    }
}
