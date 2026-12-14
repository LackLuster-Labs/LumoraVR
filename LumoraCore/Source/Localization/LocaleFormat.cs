// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Globalization;
using System.Text;

namespace Lumora.Core.Localization;

// supports string.Format fields plus plural/select branches with =N overriding plural categories
// doubled braces escape only outside branches and malformed input returns unchanged - xlinka
public static class LocaleFormat
{
    private const string Plural = "plural";
    private const string Select = "select";

    public static string Format(string? pattern, object?[]? args, string? language = null)
    {
        if (string.IsNullOrEmpty(pattern))
            return pattern ?? string.Empty;
        // no arguments = the line as written, braces and all, callers count on it
        if (args == null || args.Length == 0)
            return pattern!;

        var builder = new StringBuilder(pattern!.Length + 16);
        int at = 0;
        try
        {
            if (!AppendText(builder, pattern, ref at, args, language ?? LocaleManager.BaseLocale, null, inBranch: false))
                return pattern;
        }
        catch (FormatException)
        {
            return pattern;
        }
        return builder.ToString();
    }

    private static bool AppendText(StringBuilder builder, string p, ref int i, object?[] args, string language, string? count, bool inBranch)
    {
        while (i < p.Length)
        {
            char c = p[i];
            if (c == '{')
            {
                if (!inBranch && i + 1 < p.Length && p[i + 1] == '{')
                {
                    builder.Append('{');
                    i += 2;
                    continue;
                }
                if (!AppendPlaceholder(builder, p, ref i, args, language, count))
                    return false;
                continue;
            }
            if (c == '}')
            {
                if (inBranch)
                {
                    i++;
                    return true;
                }
                if (i + 1 < p.Length && p[i + 1] == '}')
                {
                    builder.Append('}');
                    i += 2;
                    continue;
                }
                return false;
            }
            if (c == '#' && count != null)
            {
                builder.Append(count);
                i++;
                continue;
            }
            builder.Append(c);
            i++;
        }
        return !inBranch;
    }

    private static bool AppendPlaceholder(StringBuilder builder, string p, ref int i, object?[] args, string language, string? count)
    {
        i++;
        int index = ReadIndex(p, ref i);
        if (index < 0 || index >= args.Length)
            return false;
        SkipSpaces(p, ref i);
        if (i >= p.Length)
            return false;

        if (p[i] == '}')
        {
            i++;
            builder.Append(Text(args[index]));
            return true;
        }

        if (p[i] == ',')
        {
            int afterComma = i + 1;
            int j = afterComma;
            SkipSpaces(p, ref j);
            string word = ReadWord(p, ref j);
            if (word is Plural or Select)
            {
                SkipSpaces(p, ref j);
                if (j >= p.Length || p[j] != ',')
                    return false;
                j++;
                i = j;
                return AppendChoice(builder, p, ref i, args, index, language, count, word == Plural);
            }
        }

        // alignment and format string go to string.Format
        int close = p.IndexOf('}', i);
        if (close < 0)
            return false;
        string spec = p.Substring(i, close - i);
        i = close + 1;
        builder.Append(string.Format(CultureInfo.CurrentCulture, "{0" + spec + "}", args[index]));
        return true;
    }

    private static bool AppendChoice(StringBuilder builder, string p, ref int i, object?[] args, int index, string language, string? outerCount, bool plural)
    {
        object? arg = args[index];
        string? category = null;
        string? exact;
        string? count = outerCount;
        if (plural)
        {
            category = PluralRules.Category(language, arg);
            exact = PluralRules.TryOperands(arg, out var operands) ? ExactText(operands) : null;
            count = Text(arg);
        }
        else
        {
            exact = Text(arg);
        }

        int best = -1;
        int bestRank = 0;
        while (true)
        {
            SkipSpaces(p, ref i);
            if (i >= p.Length)
                return false;
            if (p[i] == '}')
            {
                i++;
                break;
            }

            int selectorStart = i;
            while (i < p.Length && p[i] != '{' && p[i] != '}' && !char.IsWhiteSpace(p[i]))
                i++;
            string selector = p.Substring(selectorStart, i - selectorStart);
            SkipSpaces(p, ref i);
            if (selector.Length == 0 || i >= p.Length || p[i] != '{')
                return false;

            int bodyStart = i + 1;
            if (!SkipBranch(p, ref i))
                return false;

            int rank = Rank(selector, plural, exact, category);
            if (rank > bestRank)
            {
                bestRank = rank;
                best = bodyStart;
            }
        }

        // no branch fits and no other branch, the line is broken
        if (best < 0)
            return false;
        int at = best;
        return AppendText(builder, p, ref at, args, language, count, inBranch: true);
    }

    private static int Rank(string selector, bool plural, string? exact, string? category)
    {
        if (plural)
        {
            if (selector[0] == '=')
                return exact != null && string.Equals(selector.Substring(1), exact, StringComparison.Ordinal) ? 3 : 0;
            if (string.Equals(selector, category, StringComparison.Ordinal))
                return 2;
        }
        else if (string.Equals(selector, exact, StringComparison.Ordinal))
        {
            return 3;
        }
        return string.Equals(selector, PluralRules.Other, StringComparison.Ordinal) ? 1 : 0;
    }

    // =1 matches 1 and 1.0 alike, the number not how it was written
    private static string? ExactText(in PluralRules.Operands operands)
        => operands.N.ToString("R", CultureInfo.InvariantCulture);

    // i sits on the branch's opening brace, leaves it past the closing one
    private static bool SkipBranch(string p, ref int i)
    {
        int depth = 0;
        for (; i < p.Length; i++)
        {
            if (p[i] == '{')
            {
                depth++;
            }
            else if (p[i] == '}')
            {
                depth--;
                if (depth == 0)
                {
                    i++;
                    return true;
                }
            }
        }
        return false;
    }

    private static int ReadIndex(string p, ref int i)
    {
        SkipSpaces(p, ref i);
        int start = i;
        int value = 0;
        while (i < p.Length && p[i] >= '0' && p[i] <= '9')
        {
            if (value > 100000)
                return -1;
            value = value * 10 + (p[i] - '0');
            i++;
        }
        return i == start ? -1 : value;
    }

    private static string ReadWord(string p, ref int i)
    {
        int start = i;
        while (i < p.Length && char.IsLetter(p[i]))
            i++;
        return p.Substring(start, i - start);
    }

    private static void SkipSpaces(string p, ref int i)
    {
        while (i < p.Length && char.IsWhiteSpace(p[i]))
            i++;
    }

    private static string Text(object? arg) => Convert.ToString(arg, CultureInfo.CurrentCulture) ?? string.Empty;
}
