// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

// day of week is 0 Sunday to 6 Saturday, day of year is 1..366
[Node("Time/Dates/Split Date", Description = "The parts of a date as it reads, whatever its kind, or of a Unix Time read at an offset from UTC in hours (UTC when 0).",
    Keywords = "time of day, clock, hours, minutes, seconds, weekday, day of the week")]
public sealed class SplitDate : ValueNode
{
    public static void Run(DateTime date, out int year, out int month, out int day, out int hour, out int minute, out int second,
        out int millisecond, out int dayOfWeek, out int dayOfYear)
    {
        year = date.Year;
        month = date.Month;
        day = date.Day;
        hour = date.Hour;
        minute = date.Minute;
        second = date.Second;
        millisecond = date.Millisecond;
        dayOfWeek = (int)date.DayOfWeek;
        dayOfYear = date.DayOfYear;
    }

    // a time before year 1 or past year 9999, NaN or infinite gives every part 0 -xlinka
    public static void Run(double unixSeconds, float utcOffsetHours, out int year, out int month, out int day, out int hour, out int minute,
        out int second, out int millisecond, out int dayOfWeek, out int dayOfYear)
    {
        double seconds = unixSeconds + utcOffsetHours * 3600d;
        if (!(seconds >= -62135596800d && seconds < 253402300800d))
        {
            year = month = day = hour = minute = second = millisecond = dayOfWeek = dayOfYear = 0;
            return;
        }
        Run(DateTime.UnixEpoch.AddSeconds(seconds), out year, out month, out day, out hour, out minute, out second, out millisecond,
            out dayOfWeek, out dayOfYear);
    }
}
