// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Globalization;

namespace Lumora.Core.Assets;

// only DrawX changes, dont fuck up logical character order for carets and selection
// explicit embeddings mirrored brackets and contextual forms are unsupported - xlinka
internal static class BidiOrder
{
    private const byte L = 0, R = 1, EN = 2, N = 3;

    public static void Apply(TextShaper.Line line)
    {
        var glyphs = line.Glyphs;
        int count = glyphs.Count;
        bool any = false;
        for (int i = 0; i < count && !any; i++)
            any = IsRightToLeft(glyphs[i].Codepoint);
        if (!any)
            return;

        // clusters = a glyph with advance and the marks after it
        var heads = new List<int>(count);
        for (int i = 0; i < count; i++)
            if (heads.Count == 0 || glyphs[i].Metrics.Advance > 0f)
                heads.Add(i);
        int n = heads.Count;

        var types = new byte[n];
        byte first = N;
        for (int c = 0; c < n; c++)
        {
            types[c] = TypeOf(glyphs[heads[c]].Codepoint);
            if (first == N && types[c] is L or R)
                first = types[c];
        }
        bool rtl = first == R;
        byte edge = rtl ? R : L;

        byte strong = edge;
        for (int c = 0; c < n; c++)
        {
            if (types[c] is L or R)
                strong = types[c];
            else if (types[c] == EN && strong == L)
                types[c] = L;
        }

        for (int c = 0; c < n;)
        {
            if (types[c] != N)
            {
                c++;
                continue;
            }
            int start = c;
            while (c < n && types[c] == N)
                c++;
            byte before = start == 0 ? edge : Side(types[start - 1]);
            byte after = c == n ? edge : Side(types[c]);
            byte take = before == after ? before : edge;
            for (int k = start; k < c; k++)
                types[k] = take;
        }

        var levels = new byte[n];
        byte max = 0;
        for (int c = 0; c < n; c++)
        {
            levels[c] = rtl ? (types[c] == R ? (byte)1 : (byte)2) : types[c] switch { L => (byte)0, R => (byte)1, _ => (byte)2 };
            if (levels[c] > max)
                max = levels[c];
        }

        var order = new int[n];
        var left = new float[n];
        var width = new float[n];
        for (int c = 0; c < n; c++)
        {
            order[c] = c;
            left[c] = glyphs[heads[c]].X;
            width[c] = glyphs[heads[c]].Metrics.Advance;
        }
        for (int level = max; level >= 1; level--)
        {
            for (int j = 0; j < n;)
            {
                if (levels[order[j]] < level)
                {
                    j++;
                    continue;
                }
                int s = j;
                while (j < n && levels[order[j]] >= level)
                    j++;
                Mirror(order, left, width, s, j);
            }
        }

        for (int c = 0; c < n; c++)
        {
            int head = heads[c];
            int end = c + 1 < n ? heads[c + 1] : count;
            float shift = left[c] - glyphs[head].X;
            if (shift == 0f)
                continue;
            for (int g = head; g < end; g++)
                glyphs[g] = glyphs[g].WithDrawX(glyphs[g].X + shift);
        }
    }

    private static void Mirror(int[] order, float[] left, float[] width, int start, int end)
    {
        float low = float.MaxValue, high = float.MinValue;
        for (int k = start; k < end; k++)
        {
            int c = order[k];
            if (left[c] < low) low = left[c];
            if (left[c] + width[c] > high) high = left[c] + width[c];
        }
        for (int k = start; k < end; k++)
        {
            int c = order[k];
            left[c] = low + high - left[c] - width[c];
        }
        System.Array.Reverse(order, start, end - start);
    }

    private static byte Side(byte type) => type == L ? L : R;

    public static bool IsRightToLeft(int cp) => cp is >= 0x0590 and <= 0x08FF or >= 0xFB1D and <= 0xFDFF
        or >= 0xFE70 and <= 0xFEFE or >= 0x10800 and <= 0x10FFF or >= 0x1E800 and <= 0x1EFFF;

    private static byte TypeOf(int cp)
    {
        if (cp is >= '0' and <= '9' or >= 0x0660 and <= 0x0669 or >= 0x06F0 and <= 0x06F9 or >= 0xFF10 and <= 0xFF19)
            return EN;
        if (IsRightToLeft(cp))
            return R;
        if (cp == TextShaper.SpriteGlyph)
            return N;
        var category = cp <= 0xFFFF ? CharUnicodeInfo.GetUnicodeCategory((char)cp) : CharUnicodeInfo.GetUnicodeCategory(cp);
        return category switch
        {
            UnicodeCategory.UppercaseLetter or UnicodeCategory.LowercaseLetter or UnicodeCategory.TitlecaseLetter
                or UnicodeCategory.ModifierLetter or UnicodeCategory.OtherLetter or UnicodeCategory.NonSpacingMark
                or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark or UnicodeCategory.DecimalDigitNumber
                or UnicodeCategory.LetterNumber => L,
            _ => N,
        };
    }
}
