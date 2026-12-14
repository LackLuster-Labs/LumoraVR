// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// a UTC date comes back as is. local or unspecified ones are read in the running machine's time zone
[Node("Time/Dates/To Universal Time", Description = "The date in UTC.")]
public sealed class DateToUniversal : ReadNode
{
    [return: Port("utc")]
    public static DateTime Run(ScriptContext ctx, DateTime date)
    {
        if (date.Kind == DateTimeKind.Utc)
            return date;
        return date.ToUniversalTime();
    }
}
