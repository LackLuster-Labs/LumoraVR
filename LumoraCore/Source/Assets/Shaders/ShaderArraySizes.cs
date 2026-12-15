// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Lumora.Core.Assets;

// array sizes in shader source, a size can be a sum of numbers and const ints
internal static class ShaderArraySizes
{
    private static readonly Regex Constant = new(@"\bconst\s+(?:(?:lowp|mediump|highp)\s+)?u?int\s+([^;]+);", RegexOptions.Compiled);
    private static readonly Regex Part = new(@"(\w+)\s*=\s*([^,;]+)", RegexOptions.Compiled);
    private static readonly Regex Uniform = new(@"\buniform\b[^;]*;", RegexOptions.Compiled);
    // matches float[4] x, float x[4] and the b of float a[4], b[4]. reading an element like a[i] = b[4] has
    // no type in front so it doesnt match
    private static readonly Regex Declared = new(
        @"\b(?:(?:void|bool|int|uint|float|[biu]?vec[234]|mat[234]|[A-Z]\w*)\s*\[([^\[\]]+)\]\s*[\w(]|(?:bool|int|uint|float|[biu]?vec[234]|mat[234]|[A-Z]\w*)\s+\w+\s*((?:\[[^\[\]]+\][^;{}()]*)+))",
        RegexOptions.Compiled);
    private static readonly Regex Size = new(@"\[([^\[\]]+)\]", RegexOptions.Compiled);

    public static Dictionary<string, long> Constants(string code)
    {
        var found = new Dictionary<string, long>(StringComparer.Ordinal);
        foreach (Match match in Constant.Matches(code))
        {
            foreach (Match part in Part.Matches(match.Groups[1].Value))
            {
                if (TryRead(part.Groups[2].Value, found, out long value))
                    found[part.Groups[1].Value] = value;
            }
        }
        return found;
    }

    // entries of every array but the uniforms
    public static long Entries(string code, Dictionary<string, long> constants)
    {
        if (!code.Contains('['))
            return 0;
        long total = 0;
        foreach (Match match in Declared.Matches(Uniform.Replace(code, ";")))
        {
            if (match.Groups[1].Success)
                Add(match.Groups[1].Value);
            foreach (Match size in Size.Matches(match.Groups[2].Value))
                Add(size.Groups[1].Value);
        }
        return total;

        void Add(string text)
        {
            if (TryRead(text, constants, out long size) && size > 0)
                total = System.Math.Min(total + size, int.MaxValue);
        }
    }

    public static bool TryRead(string text, Dictionary<string, long> constants, out long value)
    {
        int at = 0;
        return Sum(text, ref at, constants, 0, out value) && Skip(text, ref at) >= text.Length && value is >= -int.MaxValue and <= int.MaxValue;
    }

    private static int Skip(string text, ref int at)
    {
        while (at < text.Length && char.IsWhiteSpace(text[at]))
            at++;
        return at;
    }

    private static bool Sum(string text, ref int at, Dictionary<string, long> constants, int depth, out long value)
    {
        if (!Product(text, ref at, constants, depth, out value))
            return false;
        while (Skip(text, ref at) < text.Length && text[at] is '+' or '-')
        {
            char op = text[at++];
            if (!Product(text, ref at, constants, depth, out long next))
                return false;
            value = Held(op == '+' ? value + next : value - next);
        }
        return true;
    }

    private static bool Product(string text, ref int at, Dictionary<string, long> constants, int depth, out long value)
    {
        if (!Single(text, ref at, constants, depth, out value))
            return false;
        while (Skip(text, ref at) < text.Length && text[at] is '*' or '/' or '%')
        {
            char op = text[at++];
            if (!Single(text, ref at, constants, depth, out long next) || (op != '*' && next == 0))
                return false;
            value = Held(op == '*' ? value * next : op == '/' ? value / next : value % next);
        }
        return true;
    }

    private static bool Single(string text, ref int at, Dictionary<string, long> constants, int depth, out long value)
    {
        value = 0;
        if (depth > 16 || Skip(text, ref at) >= text.Length)
            return false;
        if (text[at] is '-' or '+')
        {
            bool minus = text[at++] == '-';
            if (!Single(text, ref at, constants, depth + 1, out value))
                return false;
            value = minus ? -value : value;
            return true;
        }
        if (text[at] == '(')
        {
            at++;
            if (!Sum(text, ref at, constants, depth + 1, out value) || Skip(text, ref at) >= text.Length || text[at] != ')')
                return false;
            at++;
            return true;
        }
        int start = at;
        while (at < text.Length && (char.IsLetterOrDigit(text[at]) || text[at] == '_'))
            at++;
        var word = text[start..at];
        if (word.Length == 0)
            return false;
        if (constants.TryGetValue(word, out value))
            return true;
        var digits = word.TrimEnd('u', 'U');
        return digits.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? long.TryParse(digits.AsSpan(2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value) && value >= 0
            : long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    // clamped so a sum cant overflow back to a small number
    private static long Held(long value) => System.Math.Clamp(value, -int.MaxValue, int.MaxValue);
}
