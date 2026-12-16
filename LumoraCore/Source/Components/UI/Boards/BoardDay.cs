// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Globalization;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI.Boards;

internal enum DayGroup
{
    Today,
    Tomorrow,
    ThisWeek,
    Later,
    Past,
}

// a date alone with no time or zone, read against the readers own local day
internal static class BoardDay
{
    private const string Format = "yyyy-MM-dd";

    public static DateOnly Today => DateOnly.FromDateTime(DateTime.Now);

    public static string Write(DateOnly day) => day.ToString(Format, CultureInfo.InvariantCulture);

    public static bool Read(string? text, out DateOnly day)
        => DateOnly.TryParseExact(text, Format, CultureInfo.InvariantCulture, DateTimeStyles.None, out day);

    public static CultureInfo Culture => PlayerCulture.Current;

    public static DayGroup GroupOf(DateOnly day)
    {
        int ahead = day.DayNumber - Today.DayNumber;
        if (ahead < 0)
            return DayGroup.Past;
        if (ahead <= 1)
            return ahead == 0 ? DayGroup.Today : DayGroup.Tomorrow;
        var first = Culture.DateTimeFormat.FirstDayOfWeek;
        int into = ((int)Today.DayOfWeek - (int)first + 7) % 7;
        return ahead < 7 - into ? DayGroup.ThisWeek : DayGroup.Later;
    }

    public static string Say(DateOnly day)
    {
        switch (day.DayNumber - Today.DayNumber)
        {
            case 0: return BoardLocale.Today.Resolve();
            case 1: return BoardLocale.Tomorrow.Resolve();
            case -1: return BoardLocale.Yesterday.Resolve();
        }
        return PlayerCulture.Weekday(day.ToDateTime(TimeOnly.MinValue));
    }

    // the widest label any day around today can get, for a button that has to hold all of them
    public static string Longest(BoardParts parts)
    {
        string longest = BoardLocale.Day.Resolve();
        float wide = parts.Width(longest, BoardParts.FontSmall);
        for (int i = -5; i < 12; i++)
        {
            string words = Say(new DateOnly(Today.Year, Today.Month, 28).AddMonths(i));
            float own = parts.Width(words, BoardParts.FontSmall);
            if (own <= wide)
                continue;
            wide = own;
            longest = words;
        }
        return longest;
    }

    public static string Say(string? text) => Read(text, out var day) ? Say(day) : string.Empty;

    public static string Month(DateOnly day) => day.ToString(Culture.DateTimeFormat.YearMonthPattern, Culture);
}
