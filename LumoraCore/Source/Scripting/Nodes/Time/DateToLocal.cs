// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Time/Dates/To Local Time", Description = "The date in the time zone of the machine running the script; an unspecified date counts as UTC.")]
public sealed class DateToLocal : ReadNode
{
    [return: Port("local")]
    public static DateTime Run(ScriptContext ctx, DateTime date)
    {
        return date.ToLocalTime();
    }
}
