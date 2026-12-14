// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

// clamps past the TimeSpan limits, NaN is zero
[Node("Time/Spans/From Minutes", Description = "A span of so many minutes, fractions too, to the nearest tick.",
    Keywords = "duration, timespan, time span, make duration")]
public sealed class SpanFromMinutes : ValueNode
{
    [return: Port("span")]
    public static TimeSpan Run(double minutes) => TimeTicks.Span(minutes * TimeSpan.TicksPerMinute);
}
