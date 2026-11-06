// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Networking.Osc;

// NTP time tags, seconds since 1900 in the high 32 bits, binary fraction in the low 32
// first era only, past 2036 a tag wraps and the format cant tell
public static class OscTime
{
    public const ulong Immediately = 1;

    private static readonly DateTime Epoch = new(1900, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime EraEnd = Epoch.AddSeconds(uint.MaxValue);

    public static DateTime ToDateTime(ulong ntp)
    {
        long seconds = (long)(ntp >> 32);
        long fraction = (long)(ntp & 0xFFFFFFFF);
        return new DateTime(Epoch.Ticks + seconds * TimeSpan.TicksPerSecond + ((fraction * TimeSpan.TicksPerSecond) >> 32), DateTimeKind.Utc);
    }

    // unspecified kind is read as UTC, same value gives the same tag on every machine
    public static ulong FromDateTime(DateTime time)
    {
        var utc = time.Kind == DateTimeKind.Local ? time.ToUniversalTime() : DateTime.SpecifyKind(time, DateTimeKind.Utc);
        if (utc <= Epoch)
            return 0;
        if (utc >= EraEnd)
            return (ulong)uint.MaxValue << 32;
        long ticks = utc.Ticks - Epoch.Ticks;
        ulong seconds = (ulong)(ticks / TimeSpan.TicksPerSecond);
        ulong rest = (ulong)(ticks % TimeSpan.TicksPerSecond);
        return (seconds << 32) | ((rest << 32) / TimeSpan.TicksPerSecond);
    }
}
