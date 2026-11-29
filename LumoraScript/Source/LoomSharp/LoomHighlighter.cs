// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Script.LoomSharp;

// Highlight each visible line independently, even when syntax is incomplete. Only reference names require whole-document context. - xlinka
public static class LoomHighlighter
{
    // the names ref lines give, up to the tables
    public static HashSet<string> Refs(string text)
    {
        var refs = new HashSet<string>(System.StringComparer.Ordinal);
        int at = 0;
        while (at < text.Length)
        {
            int end = text.IndexOf('\n', at);
            if (end < 0)
                end = text.Length;
            int i = at;
            while (i < end && text[i] is ' ' or '\t' or ' ')
                i++;
            if (i < end && text[i] == '#')
                break;
            if (end - i > 4 && string.CompareOrdinal(text, i, "ref ", 0, 4) == 0)
                RefName(text, i + 4, end, refs);
            at = end + 1;
        }
        return refs;
    }

    // ref <type>[<...>] name or ref <type> "name" as alias
    private static void RefName(string text, int i, int end, HashSet<string> refs)
    {
        i = SkipSpace(text, i, end);
        if (i < end && text[i] == '"')
            i = StringEnd(text, i, end);
        else
            i = WordEnd(text, i, end);
        if (i < end && text[i] == '<')
            i = SignatureEnd(text, i, end);
        i = SkipSpace(text, i, end);
        if (i < end && text[i] == '"')
        {
            i = SkipSpace(text, StringEnd(text, i, end), end);
            if (end - i > 3 && string.CompareOrdinal(text, i, "as", 0, 2) == 0 && text[i + 2] is ' ' or '\t' or ' ')
                i = SkipSpace(text, i + 2, end);
            else
                return;
        }
        int start = i;
        i = WordEnd(text, i, end);
        if (i > start)
            refs.Add(text[start..i]);
    }

    // spans for text[from..to), one line. table = a line of the #layout or #order tables
    public static void Line(string text, int from, int to, IReadOnlySet<string>? refs, bool table, List<LoomTintSpan> into)
    {
        int first = SkipSpace(text, from, to);
        if (table || first < to && text[first] == '#')
        {
            if (first < to)
                into.Add(new LoomTintSpan(first, to - first, LoomTint.Table));
            return;
        }
        int i = from;
        bool typeNext = false;
        bool nameNext = false;
        while (i < to)
        {
            char c = text[i];
            if (c is ' ' or '\t' or ' ' or '\r')
            {
                i++;
                continue;
            }
            if (c == '/' && i + 1 < to && text[i + 1] == '/')
            {
                into.Add(new LoomTintSpan(i, to - i, LoomTint.Comment));
                return;
            }
            if (c == '"')
            {
                int end = StringEnd(text, i, to);
                into.Add(new LoomTintSpan(i, end - i, LoomTint.String));
                i = end;
                continue;
            }
            if (char.IsAsciiDigit(c))
            {
                int end = NumberEnd(text, i, to);
                into.Add(new LoomTintSpan(i, end - i, LoomTint.Number));
                i = end;
                continue;
            }
            if (char.IsAsciiLetter(c) || c == '_')
            {
                int end = WordEnd(text, i, to);
                var word = text[i..end];
                LoomTint tint;
                if (LoomSpelling.IsKeyword(word))
                {
                    tint = word is "true" or "false" or "null" ? LoomTint.Literal : LoomTint.Keyword;
                    typeNext = word is "stored" or "local" or "const" or "ref";
                    nameNext = word is "as" or "let" or "var" or "chain" or "func";
                    into.Add(new LoomTintSpan(i, end - i, tint));
                    i = end;
                    if (end < to && text[end] == '<')
                        i = Signature(text, end, to, into);
                    continue;
                }
                int next = SkipSpace(text, end, to);
                bool declared = typeNext;
                if (typeNext)
                    tint = LoomTint.Type;
                else if (end < to && text[end] == '<' || next < to && text[next] == '(')
                    tint = LoomTint.Call;
                else if (nameNext)
                    tint = LoomTint.Name;
                else if (refs != null && refs.Contains(word))
                    tint = LoomTint.Ref;
                else
                    tint = LoomTint.Plain;
                typeNext = false;
                // the word after a declared type is the name it declares
                nameNext = declared;
                into.Add(new LoomTintSpan(i, end - i, tint));
                i = end;
                if (end < to && text[end] == '<')
                    i = Signature(text, end, to, into);
                continue;
            }
            if (c == '@' || c == '&' && i + 1 < to && (char.IsAsciiLetter(text[i + 1]) || text[i + 1] == '_'))
            {
                int end = i + 1;
                while (end < to && (char.IsAsciiLetterOrDigit(text[end]) || text[end] is '_' or '-'))
                    end++;
                into.Add(new LoomTintSpan(i, end - i, LoomTint.Ref));
                i = end;
                continue;
            }
            typeNext = false;
            nameNext = false;
            into.Add(new LoomTintSpan(i, 1, LoomTint.Punctuation));
            i++;
        }
    }

    // <int3,list<float3>> as brackets and type words, <"..."> as a string inside its brackets
    private static int Signature(string text, int i, int to, List<LoomTintSpan> into)
    {
        int depth = 0;
        while (i < to)
        {
            char c = text[i];
            if (c == '"')
            {
                int end = StringEnd(text, i, to);
                into.Add(new LoomTintSpan(i, end - i, LoomTint.String));
                i = end;
                continue;
            }
            if (char.IsAsciiLetterOrDigit(c) || c == '_')
            {
                int end = i;
                while (end < to && (char.IsAsciiLetterOrDigit(text[end]) || text[end] == '_'))
                    end++;
                into.Add(new LoomTintSpan(i, end - i, LoomTint.Type));
                i = end;
                continue;
            }
            if (!LoomLexer.IsSignatureChar(c))
                return i;
            into.Add(new LoomTintSpan(i, 1, LoomTint.Punctuation));
            i++;
            if (c == '<')
                depth++;
            else if (c == '>' && --depth <= 0)
                return i;
        }
        return i;
    }

    private static int SkipSpace(string text, int i, int to)
    {
        while (i < to && text[i] is ' ' or '\t' or ' ' or '\r')
            i++;
        return i;
    }

    private static int WordEnd(string text, int i, int to)
    {
        while (i < to && (char.IsAsciiLetterOrDigit(text[i]) || text[i] == '_'))
            i++;
        return i;
    }

    private static int StringEnd(string text, int i, int to)
    {
        i++;
        while (i < to)
        {
            char c = text[i++];
            if (c == '\\' && i < to)
                i++;
            else if (c == '"')
                break;
        }
        return i;
    }

    private static int SignatureEnd(string text, int i, int to)
    {
        int depth = 0;
        for (; i < to; i++)
        {
            if (text[i] == '<')
                depth++;
            else if (text[i] == '>' && --depth <= 0)
                return i + 1;
        }
        return i;
    }

    private static int NumberEnd(string text, int i, int to)
    {
        while (i < to && char.IsAsciiDigit(text[i]))
            i++;
        if (i + 1 < to && text[i] == '.' && char.IsAsciiDigit(text[i + 1]))
        {
            i++;
            while (i < to && char.IsAsciiDigit(text[i]))
                i++;
        }
        if (i < to && text[i] is 'e' or 'E')
        {
            int mark = i + 1;
            if (mark < to && text[mark] is '+' or '-')
                mark++;
            if (mark < to && char.IsAsciiDigit(text[mark]))
            {
                i = mark;
                while (i < to && char.IsAsciiDigit(text[i]))
                    i++;
            }
        }
        if (i < to && text[i] is 'f' or 'F' or 'd' or 'D' or 'L')
            i++;
        return i;
    }
}
