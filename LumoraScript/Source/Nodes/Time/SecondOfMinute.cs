// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

[Node("Time/Dates/Second", Hidden = true, Description = "Retired: use Split Date with a Unix Time, which gives the second along with the rest of the date. 0 to 59, from a Unix Time and an offset from UTC in hours.")]
public sealed class SecondOfMinute : ValueNode
{
    public static int Run(double unixSeconds, float utcOffsetHours)
    {
        double seconds = unixSeconds + utcOffsetHours * 3600d;
        if (!(seconds >= -62135596800d && seconds < 253402300800d))
            return 0;
        return DateTime.UnixEpoch.AddSeconds(seconds).Second;
    }
}
