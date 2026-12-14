// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text;

namespace Lumora.Core.Files;

public static class TextDecoding
{
    // the asset every peer pulls for a text panel holds at most this much. a longer file is cut on a line end, or
    // comes in whole as a raw file, which only moves on request
    public const int MaxBytes = 8 * 1024 * 1024;

    // one page is one Text graphic so one mesh, past this the rebuild shows as a hitch
    public const int PageChars = 12000;

    private const double ControlShare = 0.02;

    public readonly struct Decoded
    {
        public readonly string? Text;
        public readonly string Encoding;
        public readonly bool Binary;

        public Decoded(string? text, string encoding, bool binary)
        {
            Text = text;
            Encoding = encoding;
            Binary = binary;
        }
    }

    public static Decoded Decode(byte[] bytes, int count)
    {
        var data = bytes.AsSpan(0, count);

        if (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF)
            return Strict(bytes, 3, count - 3, "UTF-8");
        if (data.Length >= 4 && data[0] == 0xFF && data[1] == 0xFE && data[2] == 0 && data[3] == 0)
            return new Decoded(System.Text.Encoding.UTF32.GetString(bytes, 4, (count - 4) & ~3), "UTF-32", false);
        if (data.Length >= 4 && data[0] == 0 && data[1] == 0 && data[2] == 0xFE && data[3] == 0xFF)
            return new Decoded(new UTF32Encoding(true, false).GetString(bytes, 4, (count - 4) & ~3), "UTF-32", false);
        if (data.Length >= 2 && data[0] == 0xFF && data[1] == 0xFE)
            return new Decoded(System.Text.Encoding.Unicode.GetString(bytes, 2, (count - 2) & ~1), "UTF-16", false);
        if (data.Length >= 2 && data[0] == 0xFE && data[1] == 0xFF)
            return new Decoded(System.Text.Encoding.BigEndianUnicode.GetString(bytes, 2, (count - 2) & ~1), "UTF-16", false);

        if (BareUtf16(data, out bool bigEndian))
        {
            var encoding = bigEndian ? System.Text.Encoding.BigEndianUnicode : System.Text.Encoding.Unicode;
            return new Decoded(encoding.GetString(bytes, 0, count & ~1), "UTF-16", false);
        }

        if (LooksBinary(data))
            return new Decoded(null, string.Empty, true);

        return Strict(bytes, 0, count, "UTF-8");
    }

    private static Decoded Strict(byte[] bytes, int start, int count, string name)
    {
        count = WithoutCutTail(bytes, start, count);
        try
        {
            return new Decoded(new UTF8Encoding(false, true).GetString(bytes, start, count), name, false);
        }
        catch (DecoderFallbackException)
        {
            return new Decoded(System.Text.Encoding.Latin1.GetString(bytes, start, count), "Latin-1", false);
        }
    }

    // a read cap can land inside a multi-byte character, only the last few bytes get looked at
    private static int WithoutCutTail(byte[] bytes, int start, int count)
    {
        for (int back = 1; back <= 3 && back <= count; back++)
        {
            byte b = bytes[start + count - back];
            if ((b & 0xC0) == 0x80)
                continue;
            int need = b >= 0xF0 ? 4 : b >= 0xE0 ? 3 : b >= 0xC0 ? 2 : 1;
            return need > back ? count - back : count;
        }
        return count;
    }

    public static bool LooksBinary(ReadOnlySpan<byte> data)
    {
        int controls = 0;
        foreach (byte b in data)
        {
            if (b == 0)
                return true;
            if (b < 8 || (b > 13 && b < 27) || (b > 27 && b < 32) || b == 127)
                controls++;
        }
        return data.Length > 0 && controls > data.Length * ControlShare;
    }

    private static bool BareUtf16(ReadOnlySpan<byte> data, out bool bigEndian)
    {
        bigEndian = false;
        int sample = System.Math.Min(data.Length & ~1, 4096);
        if (sample < 4)
            return false;
        int oddZeros = 0, evenZeros = 0;
        for (int i = 0; i < sample; i += 2)
        {
            if (data[i] == 0)
                evenZeros++;
            if (data[i + 1] == 0)
                oddZeros++;
        }
        int pairs = sample / 2;
        if (oddZeros > pairs * 0.4 && evenZeros < pairs * 0.05)
            return true;
        if (evenZeros > pairs * 0.4 && oddZeros < pairs * 0.05)
        {
            bigEndian = true;
            return true;
        }
        return false;
    }

    // text draws with rich text off so tags show as text. strips what fools the shaper or a reader, control chars,
    // direction overrides, lone surrogates
    public static string Defuse(string text)
    {
        var kept = new StringBuilder(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c == '\r')
            {
                if (i + 1 < text.Length && text[i + 1] == '\n')
                    i++;
                kept.Append('\n');
            }
            else if (c == '\n')
                kept.Append('\n');
            else if (c == '\t')
                kept.Append("    ");
            else if (char.IsControl(c) || c == '﻿' || c == '؜' || c == '‎' || c == '‏'
                     || (c >= '‪' && c <= '‮') || (c >= '⁦' && c <= '⁩'))
                continue;
            else if (char.IsHighSurrogate(c))
            {
                if (i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
                {
                    kept.Append(c).Append(text[++i]);
                }
                else
                    kept.Append('�');
            }
            else if (char.IsLowSurrogate(c))
                kept.Append('�');
            else
                kept.Append(c);
        }
        return kept.ToString();
    }

    public static int CountLines(string text)
    {
        if (text.Length == 0)
            return 0;
        int lines = 1;
        foreach (char c in text)
        {
            if (c == '\n')
                lines++;
        }
        return text[^1] == '\n' ? lines - 1 : lines;
    }

    // page starts at a line end near the limit, else a space, else the limit itself
    public static int[] PageStarts(string text, int pageChars = PageChars)
    {
        var starts = new List<int> { 0 };
        int at = 0;
        while (text.Length - at > pageChars)
        {
            int limit = at + pageChars;
            int floor = at + pageChars * 3 / 4;
            int cut = text.LastIndexOf('\n', limit - 1, limit - floor);
            if (cut < 0)
                cut = text.LastIndexOf(' ', limit - 1, limit - floor);
            int next = cut >= 0 ? cut + 1 : limit;
            if (char.IsLowSurrogate(text[next]))
                next--;
            starts.Add(next);
            at = next;
        }
        return starts.ToArray();
    }

    // longest prefix that ends on a line end, so a cut never leaves half a line
    public static int CutOnLine(byte[] bytes, int count)
    {
        int floor = System.Math.Max(0, count - 64 * 1024);
        for (int i = count - 1; i >= floor; i--)
        {
            if (bytes[i] == (byte)'\n')
                return i + 1;
        }
        return WithoutCutTail(bytes, 0, count);
    }
}
