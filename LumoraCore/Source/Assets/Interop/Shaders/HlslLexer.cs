// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;

namespace Lumora.Core.Assets.Interop.Shaders;

internal static class HlslLexer
{
    private static readonly string[] Puncts =
    {
        "<<=", ">>=", "...", "++", "--", "+=", "-=", "*=", "/=", "%=", "&=", "|=", "^=", "&&", "||", "==", "!=", "<=", ">=",
        "<<", ">>", "->", "::", "##",
    };

    // joins lines ending in a backslash and blanks comments, newlines stay so line numbers hold
    public static string Clean(string text)
    {
        var sb = new StringBuilder(text.Length);
        int i = 0;
        int pendingLines = 0;
        while (i < text.Length)
        {
            char c = text[i];
            if (c == '\\' && i + 1 < text.Length && (text[i + 1] == '\n' || text[i + 1] == '\r'))
            {
                i++;
                if (text[i] == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                    i++;
                i++;
                pendingLines++;
                continue;
            }
            if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
            {
                while (i < text.Length && text[i] != '\n')
                {
                    if (text[i] == '\\' && i + 1 < text.Length && (text[i + 1] == '\n' || text[i + 1] == '\r'))
                        break;
                    i++;
                }
                if (i < text.Length && text[i] == '\\')
                {
                    i++;
                    continue;
                }
                continue;
            }
            if (c == '/' && i + 1 < text.Length && text[i + 1] == '*')
            {
                int end = text.IndexOf("*/", i + 2, StringComparison.Ordinal);
                if (end < 0)
                    end = text.Length - 2;
                for (int k = i; k < end + 2 && k < text.Length; k++)
                    if (text[k] == '\n')
                        sb.Append('\n');
                sb.Append(' ');
                i = end + 2;
                continue;
            }
            if (c == '"')
            {
                int start = i++;
                while (i < text.Length && text[i] != '"' && text[i] != '\n')
                {
                    if (text[i] == '\\')
                        i++;
                    i++;
                }
                if (i < text.Length && text[i] == '"')
                    i++;
                sb.Append(text, start, i - start);
                continue;
            }
            if (c == '\r')
            {
                i++;
                continue;
            }
            if (c == '\n')
            {
                sb.Append('\n');
                for (; pendingLines > 0; pendingLines--)
                    sb.Append('\n');
                i++;
                continue;
            }
            sb.Append(c);
            i++;
        }
        return sb.ToString();
    }

    // one line of cleaned text, a directive's own words included
    public static List<HlslToken> Tokenize(string line, int lineNumber)
    {
        var tokens = new List<HlslToken>();
        int i = 0;
        bool space = false;
        while (i < line.Length)
        {
            char c = line[i];
            if (char.IsWhiteSpace(c))
            {
                space = true;
                i++;
                continue;
            }
            int start = i;
            if (char.IsLetter(c) || c == '_')
            {
                while (i < line.Length && (char.IsLetterOrDigit(line[i]) || line[i] == '_'))
                    i++;
                tokens.Add(new HlslToken(HlslTokenKind.Identifier, line[start..i], lineNumber, space));
            }
            else if (char.IsDigit(c) || (c == '.' && i + 1 < line.Length && char.IsDigit(line[i + 1])))
            {
                if (c == '0' && i + 1 < line.Length && (line[i + 1] == 'x' || line[i + 1] == 'X'))
                {
                    i += 2;
                    while (i < line.Length && (Uri.IsHexDigit(line[i]) || line[i] == 'u' || line[i] == 'U' || line[i] == 'l' || line[i] == 'L'))
                        i++;
                }
                else
                {
                    // one point per number, 0.0.xxx is a literal and a swizzle
                    bool point = false;
                    while (i < line.Length)
                    {
                        char d = line[i];
                        if (char.IsDigit(d))
                            i++;
                        else if (d == '.' && !point && !(i + 1 < line.Length && char.IsLetter(line[i + 1]) && line[i + 1] is not ('f' or 'F' or 'h' or 'H' or 'e' or 'E')))
                        {
                            point = true;
                            i++;
                        }
                        else if ((d == 'e' || d == 'E') && i + 1 < line.Length
                            && (char.IsDigit(line[i + 1]) || ((line[i + 1] == '+' || line[i + 1] == '-') && i + 2 < line.Length && char.IsDigit(line[i + 2]))))
                            i += 2;
                        else
                            break;
                    }
                    while (i < line.Length && "fFhHuUlL".IndexOf(line[i]) >= 0)
                        i++;
                    // 1.#INF and friends, a broken literal either way
                    if (i < line.Length && line[i] == '#')
                    {
                        i++;
                        while (i < line.Length && char.IsLetter(line[i]))
                            i++;
                    }
                }
                tokens.Add(new HlslToken(HlslTokenKind.Number, line[start..i], lineNumber, space));
            }
            else if (c == '"')
            {
                i++;
                while (i < line.Length && line[i] != '"')
                {
                    if (line[i] == '\\')
                        i++;
                    i++;
                }
                i = System.Math.Min(i + 1, line.Length);
                tokens.Add(new HlslToken(HlslTokenKind.String, line[start..i], lineNumber, space));
            }
            else
            {
                string? matched = null;
                foreach (var p in Puncts)
                {
                    if (string.CompareOrdinal(line, i, p, 0, p.Length) == 0)
                    {
                        matched = p;
                        break;
                    }
                }
                matched ??= c.ToString();
                i += matched.Length;
                tokens.Add(new HlslToken(HlslTokenKind.Punct, matched, lineNumber, space));
            }
            space = false;
        }
        return tokens;
    }
}
