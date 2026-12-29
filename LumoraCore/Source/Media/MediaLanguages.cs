// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Localization;

namespace Lumora.Core.Media;

// normalise two-letter, three-letter and regional track tags to shared locale keys - xlinka
public static class MediaLanguages
{
    // three letter codes, both the bibliographic and terminology spellings, plus the old two letter ones some services
    // still send for hebrew and indonesian
    private static readonly Dictionary<string, string> ToTwoLetters = new(StringComparer.OrdinalIgnoreCase)
    {
        ["eng"] = "en",
        ["jpn"] = "ja",
        ["ger"] = "de",
        ["deu"] = "de",
        ["fre"] = "fr",
        ["fra"] = "fr",
        ["spa"] = "es",
        ["ita"] = "it",
        ["por"] = "pt",
        ["rus"] = "ru",
        ["chi"] = "zh",
        ["zho"] = "zh",
        ["kor"] = "ko",
        ["ara"] = "ar",
        ["hin"] = "hi",
        ["ben"] = "bn",
        ["ind"] = "id",
        ["may"] = "ms",
        ["msa"] = "ms",
        ["tha"] = "th",
        ["vie"] = "vi",
        ["tur"] = "tr",
        ["pol"] = "pl",
        ["dut"] = "nl",
        ["nld"] = "nl",
        ["swe"] = "sv",
        ["nor"] = "no",
        ["nob"] = "no",
        ["nno"] = "no",
        ["nb"] = "no",
        ["nn"] = "no",
        ["dan"] = "da",
        ["fin"] = "fi",
        ["cze"] = "cs",
        ["ces"] = "cs",
        ["slo"] = "sk",
        ["slk"] = "sk",
        ["hun"] = "hu",
        ["rum"] = "ro",
        ["ron"] = "ro",
        ["bul"] = "bg",
        ["gre"] = "el",
        ["ell"] = "el",
        ["heb"] = "he",
        ["iw"] = "he",
        ["ukr"] = "uk",
        ["hrv"] = "hr",
        ["srp"] = "sr",
        ["slv"] = "sl",
        ["est"] = "et",
        ["lav"] = "lv",
        ["lit"] = "lt",
        ["per"] = "fa",
        ["fas"] = "fa",
        ["urd"] = "ur",
        ["tam"] = "ta",
        ["tel"] = "te",
        ["mal"] = "ml",
        ["mar"] = "mr",
        ["pan"] = "pa",
        ["guj"] = "gu",
        ["kan"] = "kn",
        ["tgl"] = "tl",
        ["fil"] = "tl",
        ["cat"] = "ca",
        ["baq"] = "eu",
        ["eus"] = "eu",
        ["glg"] = "gl",
        ["ice"] = "is",
        ["isl"] = "is",
        ["gle"] = "ga",
        ["wel"] = "cy",
        ["cym"] = "cy",
        ["swa"] = "sw",
        ["afr"] = "af",
        ["zul"] = "zu",
        ["in"] = "id",
    };

    // null when theres no key for it, the caller shows the tracks own name then
    public static string? Name(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag))
            return null;
        string trimmed = tag!.Trim().Replace('_', '-');
        // script variants are a different read, simplified and traditional chinese get their own keys
        string whole = "Language." + trimmed;
        if (LocaleManager.HasKey(LocaleManager.BaseLocale, whole))
            return whole.AsLocale(whole).Resolve();
        int dash = trimmed.IndexOf('-');
        string primary = (dash < 0 ? trimmed : trimmed.Substring(0, dash)).ToLowerInvariant();
        if (ToTwoLetters.TryGetValue(primary, out var two))
            primary = two;
        string key = "Language." + primary;
        return LocaleManager.HasKey(LocaleManager.BaseLocale, key) ? key.AsLocale(key).Resolve() : null;
    }

    // a label for every entry, the language name where theres one. two entries reading the same get their own name
    // or tag after it so "English" and "English" signs and songs stay apart
    public static string[] Labels(IReadOnlyList<(string? Language, string Name)> entries)
    {
        var labels = new string[entries.Count];
        for (int i = 0; i < entries.Count; i++)
        {
            string name = string.IsNullOrWhiteSpace(entries[i].Name) ? $"{i + 1}" : entries[i].Name.Trim();
            labels[i] = Name(entries[i].Language) ?? name;
        }
        // the tracks own name only helps when no other track reading the same has it too
        var plain = (string[])labels.Clone();
        for (int i = 0; i < entries.Count; i++)
        {
            if (Count(plain, plain[i]) < 2)
                continue;
            string extra = entries[i].Name?.Trim() ?? string.Empty;
            if (extra.Length == 0 || string.Equals(extra, plain[i], StringComparison.OrdinalIgnoreCase))
                continue;
            bool unique = true;
            for (int j = 0; j < entries.Count && unique; j++)
            {
                if (j != i && plain[j] == plain[i] && string.Equals(entries[j].Name?.Trim(), extra, StringComparison.OrdinalIgnoreCase))
                    unique = false;
            }
            if (unique)
                labels[i] = $"{plain[i]} ({extra})";
        }
        // still the same after that, number them
        var decorated = (string[])labels.Clone();
        var numbered = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < entries.Count; i++)
        {
            if (Count(decorated, decorated[i]) < 2)
                continue;
            int n = numbered.TryGetValue(decorated[i], out int at) ? at + 1 : 1;
            numbered[decorated[i]] = n;
            labels[i] = $"{decorated[i]} {n}";
        }
        return labels;
    }

    private static int Count(string[] labels, string label)
    {
        int count = 0;
        foreach (var other in labels)
        {
            if (string.Equals(other, label, StringComparison.Ordinal))
                count++;
        }
        return count;
    }

    public static bool Same(string? a, string? b)
        => !string.IsNullOrEmpty(a) && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
