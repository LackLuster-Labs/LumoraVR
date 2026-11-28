// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Assets.Interop;

internal static partial class PackageNodeTable
{
    private static void DataTime()
    {
        DataTimeText();
        Map("DateTimeDay", "SplitDate", null, ins: "DateTime=date", outs: "=day");
        Map("DateTimeYear", "SplitDate", null, ins: "DateTime=date", outs: "=year");
        Map("DateTimeDayOfYear", "SplitDate", null, ins: "DateTime=date", outs: "=dayOfYear");
        Map("TimeSpanFromTicks", "SpanFromTicks", null, ins: "Value=ticks", outs: "=span");

        // both ends inclusive in both
        Same(s =>
        {
            string type = s.Node.Class == "IsBetween_DateTime" ? "datetime" : "timespan";
            string low = s.Add("GreaterOrEqual", $"{type},{type}");
            s.In("Value", low, "a");
            s.In("Min", low, "b");
            string high = s.Add("LessOrEqual", $"{type},{type}");
            s.In("Value", high, "a");
            s.In("Max", high, "b");
            string both = s.Add("And", "bool,bool");
            s.Wire(low, "result", both, "a");
            s.Wire(high, "result", both, "b");
            s.Out("", both, "result");
        }, "IsBetween_DateTime", "IsBetween_TimeSpan");

        // UTC, machine local time when IsLocal is on
        On("FromUnixSeconds", s =>
        {
            string seconds = s.Add("ToDouble", "long");
            s.In("UnixSeconds", seconds, "value");
            string date = s.Add("DateFromUnixSeconds");
            s.Wire(seconds, "result", date, "seconds");
            if (!s.Wired("IsLocal"))
            {
                s.Out("", date, "date");
                return;
            }
            string local = s.Add("DateToLocal");
            s.Wire(date, "date", local, "date");
            string pick = s.Add("Conditional", "datetime");
            s.In("IsLocal", pick, "condition");
            s.Wire(local, "local", pick, "whenTrue");
            s.Wire(date, "date", pick, "whenFalse");
            s.Out("", pick, "result");
        });

        // the kind is an enum in the package, a number here with the same numbers, 0 neither, 1 UTC, 2 local
        On("SetDateTimeKind", s =>
        {
            if (DateKindOf(s, "Kind") is not { } kind)
            {
                s.Fail("sets a date's kind worked out as it runs, which is not carried");
                return;
            }
            string set = s.Add("SetDateKind");
            s.In("DateTime", set, "date");
            s.Set(set, "kind", (double)kind);
            s.Out("", set, "result");
        });

        // unwired year, month and day are today's in the package. kind is unspecified unless wired
        On("ConstructDateTime", s =>
        {
            if (DateKindOf(s, "Kind") is not { } kind)
            {
                s.Fail("makes a date whose kind is worked out as it runs, which is not carried");
                return;
            }
            string make = s.Add("ConstructDate");
            string? today = null;
            foreach (var (theirs, port) in new[] { ("Year", "year"), ("Month", "month"), ("Day", "day") })
            {
                if (s.Wired(theirs))
                {
                    s.In(theirs, make, port);
                    continue;
                }
                if (today == null)
                {
                    string now = s.Add("DateNow");
                    string local = s.Add("DateToLocal");
                    s.Wire(now, "date", local, "date");
                    today = s.Add("SplitDate");
                    s.Wire(local, "local", today, "date");
                }
                s.Wire(today, port, make, port);
            }
            foreach (var (theirs, port) in new[] { ("Hour", "hour"), ("Minute", "minute"), ("Second", "second"), ("Millisecond", "millisecond") })
                s.In(theirs, make, port, 0d);
            string marked = s.Add("SetDateKind");
            s.Wire(make, "date", marked, "date");
            s.Set(marked, "kind", (double)kind);
            s.Out("", marked, "result");
        });
    }

    private static void DataTimeText()
    {
        // seconds as "h:mm:ss" plus a fraction. the package rounds the fraction so 0.999 at two places reads .00 and
        // the second stays, ours truncates. max 7 places here, 10 in the package
        On("FormatAsTime", s =>
        {
            string seconds = s.Add("ToDouble", "float");
            s.In("Time", seconds, "value");
            string span = s.Add("SpanFromSeconds");
            s.Wire(seconds, "result", span, "seconds");
            string places = s.Add("Clamp", "int,int,int");
            s.In("DecimalPlaces", places, "value", 2d);
            s.Set(places, "min", 0d);
            s.Set(places, "max", 7d);
            string show = s.Add("FormatDuration", "timespan,int");
            s.Wire(span, "span", show, "span");
            s.Wire(places, "result", show, "decimals");
            s.Out("", show, "text");
        });

        // the packages pattern = minus sign, days if any, hours and minutes, seconds and ms when asked, both on when unwired
        On("FormatTimespan", s =>
        {
            string ticks = s.Add("SpanTicks");
            s.In("TimeSpan", ticks, "span");
            string negative = s.Add("LessThan", "long,long");
            s.Wire(ticks, "ticks", negative, "a");
            s.Set(negative, "b", 0d);
            string parts = s.Add("SplitSpan");
            s.In("TimeSpan", parts, "span");
            string days = s.Add("GreaterThan", "int,int");
            s.Wire(parts, "days", days, "a");
            s.Set(days, "b", 0d);
            string Part(string condition, string conditionPort, string? theirInput, string text)
            {
                string pick = s.Add("Conditional", "string");
                if (theirInput != null)
                    s.In(theirInput, pick, "condition", true);
                else
                    s.Wire(condition, conditionPort, pick, "condition");
                s.Set(pick, "whenTrue", text);
                s.Set(pick, "whenFalse", string.Empty);
                return pick;
            }
            string pattern = s.Add("Concat", "string,string,string,string,string");
            s.Wire(Part(negative, "result", null, "\\-"), "result", pattern, "a");
            s.Wire(Part(days, "result", null, "dd\\."), "result", pattern, "b");
            s.Set(pattern, "c", "hh\\:mm");
            s.Wire(Part(string.Empty, string.Empty, "ShowSeconds", "\\:ss"), "result", pattern, "d");
            s.Wire(Part(string.Empty, string.Empty, "ShowMilliseconds", "\\.fff"), "result", pattern, "e");
            string show = s.Add("FormatDuration", "timespan,string");
            s.In("TimeSpan", show, "span");
            s.Wire(pattern, "result", show, "format");
            s.Out("", show, "text");
            if (OwnCulture(s, "FormatProvider"))
                s.Problem("its culture is not carried; the span reads the same on every machine");
        });

        // April Fools checks local date and UTC minus nine hours
        // Halloween uses 31 October - xlinka
        On("IsAprilFools", s =>
        {
            string here = OnDay(s, local: true, month: 4, day: 1);
            string behind = s.Add("DateNow");
            string unix = s.Add("DateToUnixSeconds");
            s.Wire(behind, "date", unix, "date");
            string earlier = s.Add("Subtract", "double,double");
            s.Wire(unix, "seconds", earlier, "a");
            s.Set(earlier, "b", 9d * 3600d);
            string west = s.Add("DateFromUnixSeconds");
            s.Wire(earlier, "result", west, "seconds");
            string there = DayOf(s, west, "date", 4, 1);
            string either = s.Add("Or", "bool,bool");
            s.Wire(here, "result", either, "a");
            s.Wire(there, "result", either, "b");
            s.Out("", either, "result");
        });
        On("IsHalloween", s => s.Out("", OnDay(s, local: true, month: 10, day: 31), "result"));
        On("IsPrideMonth", s => s.Out("", OnDay(s, local: false, month: 6, day: null), "result"));
        On("IsBlackHistoryMonth", s => s.Out("", OnDay(s, local: true, month: 2, day: null), "result"));
        On("IsBlackHistoryMonthUK", s => s.Out("", OnDay(s, local: true, month: 10, day: null), "result"));
    }

    private static string OnDay(PackageNodeScope s, bool local, int month, int? day)
    {
        string now = s.Add("DateNow");
        if (!local)
            return DayOf(s, now, "date", month, day);
        string here = s.Add("DateToLocal");
        s.Wire(now, "date", here, "date");
        return DayOf(s, here, "local", month, day);
    }

    private static string DayOf(PackageNodeScope s, string dateNode, string datePort, int month, int? day)
    {
        string parts = s.Add("SplitDate");
        s.Wire(dateNode, datePort, parts, "date");
        string inMonth = s.Add("IsEqual", "int,int");
        s.Wire(parts, "month", inMonth, "a");
        s.Set(inMonth, "b", (double)month);
        if (day == null)
            return inMonth;
        string onDay = s.Add("IsEqual", "int,int");
        s.Wire(parts, "day", onDay, "a");
        s.Set(onDay, "b", (double)day.Value);
        string both = s.Add("And", "bool,bool");
        s.Wire(inMonth, "result", both, "a");
        s.Wire(onDay, "result", both, "b");
        return both;
    }

    // unwired = Unspecified, a constant maps by its name, null otherwise
    private static int? DateKindOf(PackageNodeScope s, string theirInput)
    {
        if (!s.Wired(theirInput))
            return 0;
        if (s.Feeder(theirInput) is { Class: "ValueInput" } constant)
            return constant.Value("Value") switch
            {
                "Utc" or 1 => 1,
                "Local" or 2 => 2,
                _ => 0,
            };
        return null;
    }
}
