// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Globalization;

namespace Lumora.Core.Localization;

// the CLDR cardinal categories, zero one two few many other. a language missing here counts like English
public static class PluralRules
{
    public const string Zero = "zero";
    public const string One = "one";
    public const string Two = "two";
    public const string Few = "few";
    public const string Many = "many";
    public const string Other = "other";

    // n the absolute value, i its whole part, v how many fraction digits were written, f those digits, t f without
    // trailing zeros. 1.50 is i 1 v 2 f 50 t 5, written digits count so 1.0 files is plural in English
    public readonly struct Operands
    {
        public readonly double N;
        public readonly long I;
        public readonly int V;
        public readonly long F;
        public readonly long T;

        public Operands(double n, long i, int v, long f, long t)
        {
            N = n;
            I = i;
            V = v;
            F = f;
            T = t;
        }

        public bool IsWhole => V == 0 && N == System.Math.Floor(N);
    }

    public static bool TryOperands(object? value, out Operands operands)
    {
        switch (value)
        {
            case null:
                operands = default;
                return false;
            case int v: return Whole(v, out operands);
            case long v: return Whole(v, out operands);
            case short v: return Whole(v, out operands);
            case sbyte v: return Whole(v, out operands);
            case byte v: return Whole(v, out operands);
            case ushort v: return Whole(v, out operands);
            case uint v: return Whole(v, out operands);
            case ulong v: return Whole(v > long.MaxValue ? long.MaxValue : (long)v, out operands);
            case float v: return FromText(v.ToString("R", CultureInfo.InvariantCulture), out operands);
            case double v: return FromText(v.ToString("R", CultureInfo.InvariantCulture), out operands);
            case decimal v: return FromText(v.ToString(CultureInfo.InvariantCulture), out operands);
            case string s: return FromText(s, out operands);
            default: return FromText(Convert.ToString(value, CultureInfo.InvariantCulture), out operands);
        }
    }

    private static bool Whole(long value, out Operands operands)
    {
        long abs = value == long.MinValue ? long.MaxValue : System.Math.Abs(value);
        operands = new Operands(abs, abs, 0, 0, 0);
        return true;
    }

    // plain digits with an optional sign and point, an exponent or anything else is no number
    private static bool FromText(string? text, out Operands operands)
    {
        operands = default;
        if (string.IsNullOrWhiteSpace(text))
            return false;
        string s = text!.Trim();
        int at = s[0] is '-' or '+' ? 1 : 0;
        int point = s.IndexOf('.', at);
        string whole = point < 0 ? s.Substring(at) : s.Substring(at, point - at);
        string fraction = point < 0 ? string.Empty : s.Substring(point + 1);
        if (whole.Length == 0 && fraction.Length == 0)
            return false;
        for (int k = 0; k < whole.Length; k++)
            if (whole[k] < '0' || whole[k] > '9') return false;
        for (int k = 0; k < fraction.Length; k++)
            if (fraction[k] < '0' || fraction[k] > '9') return false;
        if (!double.TryParse(s.Substring(at), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double n))
            return false;
        long i = whole.Length == 0 ? 0 : long.TryParse(whole, NumberStyles.None, CultureInfo.InvariantCulture, out var wi) ? wi : long.MaxValue;
        // a long holds 18 digits, a longer fraction keeps its first 18
        string f18 = fraction.Length > 18 ? fraction.Substring(0, 18) : fraction;
        long f = f18.Length == 0 ? 0 : long.Parse(f18, CultureInfo.InvariantCulture);
        string trimmed = f18.TrimEnd('0');
        long t = trimmed.Length == 0 ? 0 : long.Parse(trimmed, CultureInfo.InvariantCulture);
        operands = new Operands(n, i, fraction.Length, f, t);
        return true;
    }

    public static string Category(string? language, object? value)
        => TryOperands(value, out var operands) ? Category(language, in operands) : Other;

    public static string Category(string? language, in Operands o)
    {
        string main = LocaleManager.MainLanguage(language);
        double n = o.N;
        long i = o.I;
        int v = o.V;
        long f = o.F;
        long t = o.T;
        switch (main)
        {
            case "ja":
            case "zh":
            case "ko":
            case "th":
            case "vi":
            case "id":
            case "in":
            case "ms":
            case "lo":
            case "my":
            case "km":
            case "jv":
            case "yue":
            case "yo":
            case "ig":
            case "bo":
            case "dz":
            case "su":
            case "to":
            case "wo":
            case "sah":
            case "kea":
            case "ii":
                return Other;

            case "da":
                return n == 1 || (t != 0 && (i == 0 || i == 1)) ? One : Other;

            case "is":
                return (t == 0 && i % 10 == 1 && i % 100 != 11) || (t % 10 == 1 && t % 100 != 11) ? One : Other;

            case "hi":
            case "bn":
            case "fa":
            case "gu":
            case "kn":
            case "zu":
            case "am":
            case "as":
            case "pcm":
                return i == 0 || n == 1 ? One : Other;

            case "fr":
                if (i == 0 || i == 1)
                    return One;
                return Million(i, v) ? Many : Other;

            case "pt":
                if (IsRegion(language, "pt"))
                    return i == 1 && v == 0 ? One : Million(i, v) ? Many : Other;
                if (i == 0 || i == 1)
                    return One;
                return Million(i, v) ? Many : Other;

            case "es":
                if (n == 1)
                    return One;
                return Million(i, v) ? Many : Other;

            case "it":
            case "ca":
                if (i == 1 && v == 0)
                    return One;
                return Million(i, v) ? Many : Other;

            case "ru":
            case "uk":
                if (v != 0)
                    return Other;
                if (i % 10 == 1 && i % 100 != 11)
                    return One;
                if (In(i % 10, 2, 4) && !In(i % 100, 12, 14))
                    return Few;
                return Many;

            case "be":
                if (!o.IsWhole)
                    return Other;
                if (i % 10 == 1 && i % 100 != 11)
                    return One;
                if (In(i % 10, 2, 4) && !In(i % 100, 12, 14))
                    return Few;
                return Many;

            case "pl":
                if (i == 1 && v == 0)
                    return One;
                if (v != 0)
                    return Other;
                if (In(i % 10, 2, 4) && !In(i % 100, 12, 14))
                    return Few;
                return Many;

            case "cs":
            case "sk":
                if (i == 1 && v == 0)
                    return One;
                if (In(i, 2, 4) && v == 0)
                    return Few;
                return v != 0 ? Many : Other;

            case "hr":
            case "sr":
            case "bs":
            case "sh":
                if ((v == 0 && i % 10 == 1 && i % 100 != 11) || (f % 10 == 1 && f % 100 != 11))
                    return One;
                if ((v == 0 && In(i % 10, 2, 4) && !In(i % 100, 12, 14)) || (In(f % 10, 2, 4) && !In(f % 100, 12, 14)))
                    return Few;
                return Other;

            case "sl":
                if (v == 0 && i % 100 == 1)
                    return One;
                if (v == 0 && i % 100 == 2)
                    return Two;
                if ((v == 0 && In(i % 100, 3, 4)) || v != 0)
                    return Few;
                return Other;

            case "lt":
                if (f != 0)
                    return Many;
                if (i % 10 == 1 && !In(i % 100, 11, 19))
                    return One;
                if (In(i % 10, 2, 9) && !In(i % 100, 11, 19))
                    return Few;
                return Other;

            case "lv":
                if ((v == 0 && i % 10 == 0) || (v == 0 && In(i % 100, 11, 19)) || (v == 2 && In(f % 100, 11, 19)))
                    return Zero;
                if ((v == 0 && i % 10 == 1 && i % 100 != 11) || (v == 2 && f % 10 == 1 && f % 100 != 11) || (v != 2 && f % 10 == 1))
                    return One;
                return Other;

            case "ro":
            case "mo":
                if (i == 1 && v == 0)
                    return One;
                if (v != 0 || n == 0 || (o.IsWhole && In(i % 100, 1, 19)))
                    return Few;
                return Other;

            case "ar":
            case "ars":
                if (!o.IsWhole)
                    return Other;
                if (i == 0)
                    return Zero;
                if (i == 1)
                    return One;
                if (i == 2)
                    return Two;
                if (In(i % 100, 3, 10))
                    return Few;
                if (In(i % 100, 11, 99))
                    return Many;
                return Other;

            case "he":
            case "iw":
                if ((i == 1 && v == 0) || (i == 0 && v != 0))
                    return One;
                if (i == 2 && v == 0)
                    return Two;
                return Other;

            case "ga":
                if (!o.IsWhole)
                    return Other;
                if (i == 1)
                    return One;
                if (i == 2)
                    return Two;
                if (In(i, 3, 6))
                    return Few;
                if (In(i, 7, 10))
                    return Many;
                return Other;

            case "cy":
                if (!o.IsWhole)
                    return Other;
                return i switch
                {
                    0 => Zero,
                    1 => One,
                    2 => Two,
                    3 => Few,
                    6 => Many,
                    _ => Other,
                };

            case "mk":
                return (v == 0 && i % 10 == 1 && i % 100 != 11) || (f % 10 == 1 && f % 100 != 11) ? One : Other;

            case "fil":
            case "tl":
                if (v == 0 && (i == 1 || i == 2 || i == 3))
                    return One;
                if (v == 0 && i % 10 != 4 && i % 10 != 6 && i % 10 != 9)
                    return One;
                if (v != 0 && f % 10 != 4 && f % 10 != 6 && f % 10 != 9)
                    return One;
                return Other;

            case "mt":
                if (!o.IsWhole)
                    return Other;
                if (i == 1)
                    return One;
                if (i == 2)
                    return Two;
                if (i == 0 || In(i % 100, 3, 10))
                    return Few;
                if (In(i % 100, 11, 19))
                    return Many;
                return Other;

            case "gd":
                if (!o.IsWhole)
                    return Other;
                if (i == 1 || i == 11)
                    return One;
                if (i == 2 || i == 12)
                    return Two;
                if (In(i, 3, 10) || In(i, 13, 19))
                    return Few;
                return Other;

            case "af":
            case "az":
            case "bg":
            case "el":
            case "eo":
            case "eu":
            case "fo":
            case "ha":
            case "hu":
            case "ka":
            case "kk":
            case "ky":
            case "lb":
            case "ml":
            case "mn":
            case "mr":
            case "nb":
            case "ne":
            case "nn":
            case "no":
            case "or":
            case "ps":
            case "sq":
            case "ta":
            case "te":
            case "tk":
            case "tr":
            case "ug":
            case "uz":
            case "xh":
            case "ku":
            case "ckb":
            case "so":
            case "sd":
                return n == 1 ? One : Other;

            default:
                return i == 1 && v == 0 ? One : Other;
        }
    }

    // a million exactly, 2 million and so on, take the many form in the Romance languages
    private static bool Million(long i, int v) => v == 0 && i != 0 && i % 1000000 == 0;

    private static bool In(long value, long low, long high) => value >= low && value <= high;

    // pt-PT counts like the rest of Europe, every other pt like Brazil
    private static bool IsRegion(string? code, string main)
        => code != null && code.Length > main.Length + 1
            && string.Equals(code.Substring(main.Length + 1), "PT", StringComparison.OrdinalIgnoreCase);
}
