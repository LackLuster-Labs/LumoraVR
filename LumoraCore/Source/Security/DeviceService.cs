// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Nexus.Cloud.Cdn;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Security;

// whether the account service runs device checks, asked in the background and kept. nothing reads machine ids or
// sends them, and nothing the game does changes, until it said yes. an older service, or one with the feature off,
// leaves the game exactly as it was. the answer is never waited on except a couple of seconds at sign-in - xlinka
public static class DeviceService
{
    private static readonly TimeSpan RecheckKnown = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan RecheckUnknown = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan ProbeLimit = TimeSpan.FromSeconds(10);

    private static readonly object Gate = new();
    private static LumoraClient? _client;
    private static DeviceServiceState _state = DeviceServiceState.Unknown;
    private static DateTime _checkedAt = DateTime.MinValue;
    private static Task<DeviceServiceState>? _probe;

    public static void Attach(LumoraClient client)
    {
        lock (Gate)
            _client = client;
        _ = Probe();
    }

    // never waits, a stale answer starts a fresh ask and is used meanwhile
    public static DeviceServiceState State
    {
        get
        {
            DeviceServiceState state;
            DateTime checkedAt;
            lock (Gate)
            {
                state = _state;
                checkedAt = _checkedAt;
            }
            var age = DateTime.UtcNow - checkedAt;
            if (age > (state == DeviceServiceState.Unknown ? RecheckUnknown : RecheckKnown))
                _ = Probe();
            return state;
        }
    }

    // a sign-in waits a moment for the first answer, never longer than wait
    public static async Task<DeviceServiceState> KnownAsync(TimeSpan wait)
    {
        var state = State;
        if (state != DeviceServiceState.Unknown)
            return state;
        var probe = Probe();
        await Task.WhenAny(probe, Task.Delay(wait)).ConfigureAwait(false);
        return State;
    }

    private static Task<DeviceServiceState> Probe()
    {
        LumoraClient? client;
        lock (Gate)
        {
            if (_probe is { IsCompleted: false } running)
                return running;
            client = _client;
            if (client == null)
                return Task.FromResult(_state);
            _probe = Ask(client);
            return _probe;
        }
    }

    private static async Task<DeviceServiceState> Ask(LumoraClient client)
    {
        DeviceServiceState answer;
        try
        {
            using var limit = new CancellationTokenSource(ProbeLimit);
            answer = await client.ProbeDeviceServiceAsync(limit.Token).ConfigureAwait(false);
        }
        catch (Exception)
        {
            answer = DeviceServiceState.Unknown;
        }
        DeviceServiceState was;
        lock (Gate)
        {
            was = _state;
            // a hiccup never turns a known answer back into a guess
            if (answer != DeviceServiceState.Unknown || was == DeviceServiceState.Unknown)
                _state = answer;
            _checkedAt = DateTime.UtcNow;
        }
        if (answer != was && answer != DeviceServiceState.Unknown)
        {
            LumoraLogger.Log($"DeviceService: the account service says device checks are {(answer == DeviceServiceState.Live ? "on" : "off")}");
            if (answer == DeviceServiceState.Live)
                DeviceTraits.Start();
        }
        return answer;
    }
}
