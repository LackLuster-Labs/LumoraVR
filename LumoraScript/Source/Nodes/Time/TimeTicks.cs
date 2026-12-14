// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

// float amounts round to the nearest tick and clamp to the DateTime/TimeSpan range
// the runtime's own conversions would throw or cut a tick short. NaN counts as zero -xlinka
internal static class TimeTicks
{
    public static readonly long Epoch = DateTime.UnixEpoch.Ticks;
    public static readonly long LastDate = DateTime.MaxValue.Ticks;

    public static long Clamp(double ticks, long min, long max)
    {
        if (double.IsNaN(ticks))
            return Math.Clamp(0L, min, max);
        if (ticks <= min)
            return min;
        if (ticks >= max)
            return max;
        return (long)Math.Round(ticks);
    }

    public static TimeSpan Span(double ticks) => new(Clamp(ticks, long.MinValue, long.MaxValue));

    public static DateTime FromUnix(double ticks) => new(Epoch + Clamp(ticks, -Epoch, LastDate - Epoch), DateTimeKind.Utc);
}
