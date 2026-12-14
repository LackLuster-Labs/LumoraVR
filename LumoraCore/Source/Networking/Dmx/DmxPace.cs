// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace Lumora.Core.Networking.Dmx;

// next allowed packet time per target and universe, across every sender in every world
// wall clock on purpose, a world's time scale must not move a limit on real lights
// outlives the sender, so toggling one off and on doesn't reset it
internal static class DmxPace
{
    private const int SweepAt = 1024;

    private static readonly Dictionary<(uint Target, int Universe), long> Due = new();

    // non-level traffic gets its own negative lanes in the same table
    public const int SyncLane = -1;
    public const int TimeCodeLane = -2;
    public const int TriggerLane = -3;
    public const int CommandLane = -4;
    public const int AddressLane = -5;
    public const int RdmLane = -6;
    public const int AlternateLane = -7;
    public const int DiscoveryLane = -8;
    public const int SenderSyncLane = -9;

    // one per universe
    public static int ChannelPriorityLane(int universe) => -1000 - universe;

    public static int GoodbyeLane(int universe) => -70000 - universe;

    public static bool IsDue(uint target, int universe)
    {
        lock (Due)
            return !Due.TryGetValue((target, universe), out long due) || Stopwatch.GetTimestamp() >= due;
    }

    public static bool TryTake(uint target, int universe, float perSecond)
    {
        long now = Stopwatch.GetTimestamp();
        long step = (long)(Stopwatch.Frequency / (double)perSecond);
        var key = (target, universe);
        lock (Due)
        {
            Due.TryGetValue(key, out long due);
            if (now < due)
                return false;
            // less than a step late keeps the debt, or a frame rate near the cap only gets half of it
            // never ahead on average, due moves one whole step per packet
            Due[key] = now - due < step ? due + step : now + step;
            if (Due.Count > SweepAt)
                Sweep(now);
            return true;
        }
    }

    private static void Sweep(long now)
    {
        foreach (var key in Due.Where(pair => pair.Value < now).Select(pair => pair.Key).ToList())
            Due.Remove(key);
    }
}
