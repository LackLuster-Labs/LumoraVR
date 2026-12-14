// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Lumora.Core.Assets;

// doc comments the author wrote over a uniform, a /** */ block or a run of /// lines right above it, read per
// machine off the synced source so nothing extra goes over the wire - xlinka
public static class ShaderUniformDocs
{
    private const int TipWidth = 64;

    private static readonly Regex UniformAt = new(
        @"\G(?:instance\s+)?uniform\s+(?:(?:lowp|mediump|highp)\s+)?\w+(?:\s*\[[^\]]*\])?\s+(?<name>\w+)",
        RegexOptions.Compiled);

    private static readonly Regex Markup = new(@"\[/?(?:b|i|u|s|code|codeblock|kbd|center|color(?:=[^\]]*)?|url(?:=[^\]]*)?)\]",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static readonly ConditionalWeakTable<string, Dictionary<string, string>> Cache = new();

    public static string? Of(string? source, string? uniform)
    {
        if (string.IsNullOrEmpty(source) || string.IsNullOrEmpty(uniform))
            return null;
        return Cache.GetValue(source, Parse).TryGetValue(uniform, out var doc) ? doc : null;
    }

    public static Dictionary<string, string> Parse(string source)
    {
        var docs = new Dictionary<string, string>(StringComparer.Ordinal);
        string? pending = null;
        var lines = new StringBuilder();
        bool inLines = false;
        int i = 0, n = source.Length;
        while (i < n)
        {
            char c = source[i];
            if (char.IsWhiteSpace(c))
            {
                i++;
                continue;
            }
            if (c == '/' && i + 2 < n && source[i + 1] == '/' && source[i + 2] == '/')
            {
                int end = LineEnd(source, i);
                if (!inLines)
                    lines.Clear();
                inLines = true;
                lines.Append(source, i + 3, end - i - 3).Append('\n');
                pending = Clean(lines.ToString());
                i = end;
                continue;
            }
            inLines = false;
            if (c == '/' && i + 2 < n && source[i + 1] == '*' && source[i + 2] == '*' && !(i + 3 < n && source[i + 3] == '/'))
            {
                int end = source.IndexOf("*/", i + 3, StringComparison.Ordinal);
                if (end < 0)
                    break;
                pending = Clean(source.Substring(i + 3, end - i - 3));
                i = end + 2;
                continue;
            }
            // plain comments in between leave a waiting doc where it was
            if (c == '/' && i + 1 < n && source[i + 1] == '/')
            {
                i = LineEnd(source, i);
                continue;
            }
            if (c == '/' && i + 1 < n && source[i + 1] == '*')
            {
                int end = source.IndexOf("*/", i + 2, StringComparison.Ordinal);
                i = end < 0 ? n : end + 2;
                continue;
            }

            if (pending != null)
            {
                var match = UniformAt.Match(source, i);
                if (match.Success && pending.Length > 0)
                    docs[match.Groups["name"].Value] = pending;
                pending = null;
            }
            // on to the end of this statement or block edge, a doc only ever sits in front of one
            while (i < n && source[i] is not (';' or '{' or '}'))
            {
                if (source[i] == '/' && i + 1 < n && (source[i + 1] == '/' || source[i + 1] == '*'))
                    break;
                i++;
            }
            if (i < n && source[i] is ';' or '{' or '}')
                i++;
        }
        return docs;
    }

    private static int LineEnd(string source, int from)
    {
        int end = source.IndexOf('\n', from);
        return end < 0 ? source.Length : end;
    }

    private static string Clean(string raw)
    {
        var paragraphs = new List<string>();
        var current = new StringBuilder();
        foreach (var line in raw.Replace("\r", string.Empty).Split('\n'))
        {
            var text = line.Trim();
            while (text.StartsWith('*'))
                text = text[1..].TrimStart();
            text = Markup.Replace(text, string.Empty).Replace("[br]", "\n", StringComparison.OrdinalIgnoreCase);
            if (text.Length == 0)
            {
                if (current.Length > 0)
                {
                    paragraphs.Add(current.ToString());
                    current.Clear();
                }
                continue;
            }
            if (current.Length > 0)
                current.Append(' ');
            current.Append(text);
        }
        if (current.Length > 0)
            paragraphs.Add(current.ToString());

        var tip = new StringBuilder();
        foreach (var paragraph in paragraphs)
        {
            if (tip.Length > 0)
                tip.Append('\n');
            Wrap(paragraph, tip);
        }
        return tip.ToString();
    }

    private static void Wrap(string paragraph, StringBuilder into)
    {
        int width = 0;
        foreach (var word in paragraph.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (width > 0 && width + 1 + word.Length > TipWidth)
            {
                into.Append('\n');
                width = 0;
            }
            else if (width > 0)
            {
                into.Append(' ');
                width++;
            }
            into.Append(word);
            width += word.Length;
        }
    }
}
