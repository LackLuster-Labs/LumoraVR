// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Lumora.Core.Localization;

namespace Lumora.Core.WorldBrowsing;

// the language spoken in a session, two letter codes sent as a session tag under TagPrefix. shown by its own name so
// a speaker finds it whatever language their game is in -xlinka
public static class SessionLanguages
{
    public const string TagPrefix = "lang:";

    public static readonly IReadOnlyList<string> All = new[]
    {
        "en", "de", "fr", "es", "pt", "it", "nl", "pl", "ru", "uk", "tr", "ja", "ko", "zh", "ar", "sv", "no", "da", "fi",
        "cs", "hu", "ro", "el", "he", "hi", "id", "th", "vi",
    };

    private static readonly Dictionary<string, string> Names = new(StringComparer.Ordinal)
    {
        ["en"] = "English",
        ["de"] = "Deutsch",
        ["fr"] = "Français",
        ["es"] = "Español",
        ["pt"] = "Português",
        ["it"] = "Italiano",
        ["nl"] = "Nederlands",
        ["pl"] = "Polski",
        ["ru"] = "Русский",
        ["uk"] = "Українська",
        ["tr"] = "Türkçe",
        ["ja"] = "日本語",
        ["ko"] = "한국어",
        ["zh"] = "中文",
        ["ar"] = "العربية",
        ["sv"] = "Svenska",
        ["no"] = "Norsk",
        ["da"] = "Dansk",
        ["fi"] = "Suomi",
        ["cs"] = "Čeština",
        ["hu"] = "Magyar",
        ["ro"] = "Română",
        ["el"] = "Ελληνικά",
        ["he"] = "עברית",
        ["hi"] = "हिन्दी",
        ["id"] = "Bahasa Indonesia",
        ["th"] = "ไทย",
        ["vi"] = "Tiếng Việt",
    };

    public static string? Normalize(string? raw)
    {
        var code = raw?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(code))
            return null;
        // "pt-BR" and "zh_Hans" still name a language we list
        int cut = code.IndexOfAny(new[] { '-', '_' });
        if (cut > 0)
            code = code[..cut];
        if (code == "nb" || code == "nn")
            code = "no";
        return All.Contains(code) ? code : null;
    }

    // the language's own name, the code itself when unknown
    public static string NameOf(string? code) => code != null && Names.TryGetValue(code, out var name) ? name : code ?? string.Empty;

    // the game's language when we list it, else the system's, else null
    public static string? FromSystem()
    {
        try
        {
            return Normalize(LocaleManager.CurrentLocale) ?? Normalize(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName);
        }
        catch (Exception)
        {
            return null;
        }
    }
}
