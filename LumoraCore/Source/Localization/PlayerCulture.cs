// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Globalization;

namespace Lumora.Core.Localization;

// numbers and dates in the menu language, but this PCs own region when it speaks that language too
// so british and american dates each keep the right order - xlinka
public static class PlayerCulture
{
    public static CultureInfo Current
    {
        get
        {
            string code = LocaleManager.CurrentLocale;
            var here = CultureInfo.CurrentCulture;
            if (LocaleManager.MainLanguage(code) == here.TwoLetterISOLanguageName)
                return here;
            try
            {
                return CultureInfo.GetCultureInfo(code);
            }
            catch (CultureNotFoundException)
            {
                return here;
            }
        }
    }

    // "16 Dec 2026", in the order the language has it
    public static string Day(DateTime utc)
    {
        var culture = Current;
        return utc.ToLocalTime().ToString(FarEast(culture) ? "d" : MonthDay(culture) + " yyyy", culture);
    }

    // "Wed 16 Dec", with the year added when it isnt this one
    public static string Weekday(DateTime local)
    {
        var culture = Current;
        bool thisYear = local.Year == DateTime.Now.Year;
        // these languages write the year first and have no short month names, so the weekday goes last
        if (FarEast(culture))
        {
            var format = culture.DateTimeFormat;
            return local.ToString(thisYear ? format.MonthDayPattern + " ddd" : format.LongDatePattern.Replace("dddd", "ddd"), culture).Trim();
        }
        return local.ToString("ddd " + MonthDay(culture) + (thisYear ? string.Empty : " yyyy"), culture);
    }

    // "December 2026"
    public static string Month(DateTime when)
    {
        var culture = Current;
        return when.ToString(culture.DateTimeFormat.YearMonthPattern, culture);
    }

    private static bool FarEast(CultureInfo culture) => culture.TwoLetterISOLanguageName is "zh" or "ja" or "ko";

    private static string MonthDay(CultureInfo culture) => culture.DateTimeFormat.MonthDayPattern.Replace("MMMM", "MMM");
}
