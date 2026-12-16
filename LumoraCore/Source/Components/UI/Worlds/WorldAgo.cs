// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI.Worlds;

internal static class WorldAgo
{
    private static readonly LocaleText Now = "Worlds.Ago.Now".AsLocale("just now");
    private static LocaleText Minutes(int n) => "Worlds.Ago.Minutes".AsLocale("{0, plural, one {# minute ago} other {# minutes ago}}", n);
    private static LocaleText Hours(int n) => "Worlds.Ago.Hours".AsLocale("{0, plural, one {# hour ago} other {# hours ago}}", n);
    private static LocaleText Days(int n) => "Worlds.Ago.Days".AsLocale("{0, plural, one {# day ago} other {# days ago}}", n);

    public static string Since(DateTime when)
        => Of(DateTime.UtcNow - (when.Kind == DateTimeKind.Local ? when.ToUniversalTime() : when));

    public static string Of(TimeSpan span) => (span.TotalMinutes < 1 ? Now
        : span.TotalHours < 1 ? Minutes((int)span.TotalMinutes)
        : span.TotalDays < 1 ? Hours((int)span.TotalHours)
        : Days((int)span.TotalDays)).Resolve();
}
