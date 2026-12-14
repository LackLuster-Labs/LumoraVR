// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Time/Dates/Local Time Offset", Description = "This machine's time zone: how far its clock is from UTC right now, and the local date and time. To Local Time turns any date into this zone.",
    Keywords = "timezone, time zone, utc offset, local time")]
public sealed class LocalTimeOffset : ReadNode
{
    [return: Port("offset")]
    public static TimeSpan Run(ScriptContext ctx, out DateTime now)
    {
        var utc = DateTime.UtcNow;
        now = utc.ToLocalTime();
        return TimeZoneInfo.Local.GetUtcOffset(utc);
    }
}
