// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Lumora.Core.Assets;

// spreads a trim's disk work out: a rest after every few deletes or reads, and none of it while a world is gathering
// its assets, up to a limit so a world that streams for ever still gets trimmed
// a first trim of a huge folder then takes a few minutes in the background instead of hammering the disk -xlinka
public sealed class CachePace
{
    private const int DeletesPerRest = 8;
    private const long FreedPerRest = 64L << 20;
    private static readonly TimeSpan DeleteRest = TimeSpan.FromMilliseconds(20);
    private const double ReadBytesPerSecond = 16.0 * 1024 * 1024;
    private static readonly TimeSpan LongestYield = TimeSpan.FromSeconds(10);

    private readonly CancellationToken _ct;
    private int _sinceRest;
    private long _freedSinceRest;
    private long _restTicks;

    public int Deletes { get; private set; }
    public long Freed { get; private set; }
    public int Reads { get; private set; }
    public long ReadBytes { get; private set; }
    public TimeSpan Rested => TimeSpan.FromSeconds(_restTicks / (double)Stopwatch.Frequency);
    public CancellationToken Token => _ct;

    public CachePace(CancellationToken ct) => _ct = ct;

    public async ValueTask DeletedAsync(long bytes)
    {
        Deletes++;
        Freed += bytes;
        _freedSinceRest += bytes;
        if (++_sinceRest < DeletesPerRest && _freedSinceRest < FreedPerRest)
            return;
        _sinceRest = 0;
        _freedSinceRest = 0;
        await RestAsync(DeleteRest).ConfigureAwait(false);
    }

    // the disk time the read cost, so reading runs at a trickle whatever the folder holds
    public async ValueTask ReadAsync(long bytes)
    {
        Reads++;
        ReadBytes += bytes;
        await RestAsync(TimeSpan.FromMilliseconds(10 + bytes / ReadBytesPerSecond * 1000.0)).ConfigureAwait(false);
    }

    private async Task RestAsync(TimeSpan rest)
    {
        long started = Stopwatch.GetTimestamp();
        await Task.Delay(rest, _ct).ConfigureAwait(false);
        var until = DateTime.UtcNow + LongestYield;
        while (Networking.AssetFetcher.InFlight > 0 && DateTime.UtcNow < until)
            await Task.Delay(250, _ct).ConfigureAwait(false);
        _restTicks += Stopwatch.GetTimestamp() - started;
    }
}
