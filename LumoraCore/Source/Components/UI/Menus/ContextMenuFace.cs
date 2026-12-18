// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// stands the icon, the words and the switch or bar of every slice in one column and keeps all of it off the slices edges.
// the whole ring gets one letter size and one distance from the middle, only words from content that are too long go
// smaller by themselves - xlinka
internal static class ContextMenuFace
{
    public sealed class Part
    {
        public float Middle;
        // of the icon, or of the round mark that stands there when one of a set has no icon. 0 = neither
        public float IconSize;
        public string Words = "";
        // a smaller line under the words, a values reading or the second line of a label
        public string Small = "";
        public float ExtraWidth;
        public float ExtraHeight;
        // round mark in the corner of the slice, 0 = none
        public float2 BadgeAt;
        public float BadgeRadius;
        // the other outer corner, for when the words are in the way of the first
        public float2 BadgeElse;
        // from content, so it may take a third line, go under the least size and get cut at the end
        public bool Personal;

        public float2 IconAt;
        public float2 WordsAt;
        public float2 WordsBox;
        public float2 ExtraAt;
        public float Size;
        public int Lines;
        public bool Cut;
    }

    public const float IconSize = 19f;
    // on a 1080p screen at the size the menu starts with Least is 16 px, in a headset half a metre off it is one degree
    public const float Most = 13.8f;
    public const float Least = 12.2f;
    private const float PersonalLeast = 10.7f;
    private const float SizeStep = 0.4f;
    // of a second line. any less and a number under a word goes below Least
    public const float SmallShare = 0.96f;
    public const float LineSpacing = 0.9f;
    private const float IconGap = 2.5f;
    private const float ExtraGap = 3.5f;
    // clear of the straight edges, of the rim and of the hub side
    private const float Margin = 4f;
    private const float RimMargin = ContextMenuRing.RimWidth + 2.5f;
    private const float InnerMargin = 2.5f;

    // false while a letter is still missing from the font, then the widths are only a guess
    public static bool Lay(List<Part> parts, FontSet? font, int slices, float rim)
    {
        bool whole = true;
        foreach (var part in parts)
            whole &= Measure(font, part.Words).Whole & Measure(font, part.Small).Whole;
        Place(parts, font, slices, rim);
        return whole;
    }

    private static void Place(List<Part> parts, FontSet? font, int slices, float rim)
    {
        float width = ContextMenuRing.Width(slices);
        float home = (ContextMenuRing.Inner + rim) * 0.5f;
        float reach = (rim - ContextMenuRing.Inner) * 0.14f;
        for (float size = Most; ; size = MathF.Max(Least, size - SizeStep))
        {
            for (int step = 0; step < 9; step++)
            {
                // 0, 1, -1, 2, -2 quarters of the reach
                float at = home + (step % 2 == 0 ? -1f : 1f) * ((step + 1) / 2) * 0.25f * reach;
                bool all = true;
                foreach (var part in parts)
                    all &= Fit(part, font, size, at, width, rim, 2);
                if (all)
                    return;
            }
            if (size > Least)
                continue;
            foreach (var part in parts)
            {
                if (!Fit(part, font, Least, home, width, rim, 2))
                    Alone(part, font, home, reach, width, rim);
            }
            return;
        }
    }

    private static void Alone(Part part, FontSet? font, float home, float reach, float width, float rim)
    {
        for (float size = Least; size >= PersonalLeast - 0.01f; size -= 0.5f)
        {
            for (int step = 0; step < 9; step++)
            {
                float at = home + (step % 2 == 0 ? -1f : 1f) * ((step + 1) / 2) * 0.25f * reach;
                if (Fit(part, font, size, at, width, rim, part.Personal ? 3 : 2))
                    return;
            }
        }
        Fit(part, font, PersonalLeast, home, width, rim, 2);
        part.Cut = part.Personal;
    }

    private static bool Fit(Part part, FontSet? font, float size, float radius, float width, float rim, int most)
    {
        var words = Measure(font, part.Words);
        var small = Measure(font, part.Small);
        float line = LineHeight(font, size);
        var middle = ContextMenuRing.Direction(part.Middle) * radius;
        bool fits = false;
        for (int lines = part.Words.Length > 0 ? 1 : 0; ; lines++)
        {
            float tall = lines * line + (part.Small.Length > 0 ? line * SmallShare : 0f);
            float all = part.IconSize + tall + part.ExtraHeight
                + (part.IconSize > 0f && tall > 0f ? IconGap : 0f) + (part.ExtraHeight > 0f ? ExtraGap : 0f);
            float y = middle.y + all * 0.5f;
            bool clear = true;
            if (part.IconSize > 0f)
            {
                part.IconAt = new float2(middle.x, y - part.IconSize * 0.5f);
                clear &= Room(part, middle.x, y - 2f, y - part.IconSize + 2f, width, rim) >= part.IconSize * 0.42f;
                y -= part.IconSize + (tall > 0f ? IconGap : 0f);
            }
            // the letters stand a bit inside their line
            float room = tall > 0f ? Room(part, middle.x, y - size * 0.16f, y - tall + size * 0.2f, width, rim) : 0f;
            part.WordsAt = new float2(middle.x, y - tall * 0.5f);
            part.WordsBox = new float2(MathF.Max(room * 2f, 1f), tall + size * 0.3f);
            part.Size = size;
            part.Lines = lines;
            part.Cut = false;
            y -= tall;
            if (part.ExtraHeight > 0f)
            {
                y -= ExtraGap;
                part.ExtraAt = new float2(middle.x, y - part.ExtraHeight * 0.5f);
                clear &= Room(part, middle.x, y, y - part.ExtraHeight, width, rim) >= part.ExtraWidth * 0.5f;
            }
            float needs = MathF.Max(lines > 0 ? words.For(lines) * size : 0f, small.For(1) * size * SmallShare);
            if (part.BadgeRadius > 0f)
            {
                float letters = tall * 0.5f - size * 0.1f;
                if (Crowded(part, needs * 0.5f, letters))
                {
                    (part.BadgeAt, part.BadgeElse) = (part.BadgeElse, part.BadgeAt);
                    clear &= !Crowded(part, needs * 0.5f, letters);
                }
            }
            // a box with more room than that would put two lines back on one
            if (lines > 1)
                part.WordsBox = new float2(MathF.Min(part.WordsBox.x, needs * 1.02f), part.WordsBox.y);
            fits = clear && needs * 1.01f <= room * 2f;
            if (fits || lines >= most || lines == 0 || words.For(lines + 1) >= words.For(lines))
                return fits;
        }
    }

    private static bool Crowded(Part part, float halfWidth, float halfHeight)
        => Touches(part, part.WordsAt, halfWidth, halfHeight)
            || part.IconSize > 0f && Touches(part, part.IconAt, part.IconSize * 0.42f, part.IconSize * 0.42f)
            || part.ExtraHeight > 0f && Touches(part, part.ExtraAt, part.ExtraWidth * 0.5f, part.ExtraHeight * 0.5f);

    private static bool Touches(Part part, in float2 at, float halfWidth, float halfHeight)
    {
        float across = MathF.Max(0f, MathF.Abs(part.BadgeAt.x - at.x) - halfWidth);
        float up = MathF.Max(0f, MathF.Abs(part.BadgeAt.y - at.y) - halfHeight);
        float clear = part.BadgeRadius + 2f;
        return across * across + up * up < clear * clear;
    }

    private static float Room(Part part, float x, float top, float bottom, float width, float rim)
    {
        float room = MathF.Min(Room(part, x, top, width, rim), Room(part, x, bottom, width, rim));
        // the hub side of the slice bulges out furthest level with the middle
        return top > 0f && bottom < 0f ? MathF.Min(room, Room(part, x, 0f, width, rim)) : room;
    }

    private static float Room(Part part, float x, float y, float width, float rim)
        => ContextMenuRing.Room(x, y, part.Middle, width, ContextMenuRing.Inner + InnerMargin, rim - RimMargin, Margin);

    private static float LineHeight(FontSet? font, float size)
    {
        float tall = font is { IsValid: true } ? font.GetLineHeight(size) * LineSpacing : 0f;
        return tall > 0f ? tall : size * 1.08f;
    }

    // least width at size 1 in one, two and three lines
    public readonly struct Run
    {
        public readonly float One, Two, Three;
        // every letter was there
        public readonly bool Whole;
        public readonly int Letters;

        public Run(float one, float two, float three, bool whole, int letters)
        {
            One = one;
            Two = two;
            Three = three;
            Whole = whole;
            Letters = letters;
        }

        public float For(int lines) => lines <= 1 ? One : lines == 2 ? Two : Three;
    }

    private const float MeasureSize = 16f;
    private static readonly TextShaper Shaper = new() { KeepWords = true };
    // static because a worlds first ring is up before its font is in. letters from a fallback font come in later and off the
    // main thread, so a word that missed one gets measured again whenever the font has learned more
    private static readonly Dictionary<string, Run> Runs = new();

    public static Run Measure(FontSet? font, string words)
    {
        if (words.Length == 0)
            return new Run(0f, 0f, 0f, true, 0);
        lock (Runs)
        {
            bool known = Runs.TryGetValue(words, out var run);
            if (font is { IsValid: true } && (!known || !run.Whole && run.Letters != font.CacheGeneration))
            {
                TextShaper.RequestGlyphs(font, words, MeasureSize);
                float one = Widest(font, words, 0f, out _);
                bool whole = HasLetters(font, words);
                float two = Narrowest(font, words, one, 2);
                run = new Run(one / MeasureSize, two / MeasureSize, Narrowest(font, words, two, 3) / MeasureSize, whole, font.CacheGeneration);
                if (Runs.Count > 512)
                    Runs.Clear();
                Runs[words] = run;
                return run;
            }
            if (known)
                return run;
        }
        // nothing to measure with yet, guess a little wide
        float wide = 0f;
        foreach (char c in words)
            wide += c >= 0x1100 ? 1f : 0.6f;
        return new Run(wide, wide * 0.6f, wide * 0.45f, false, 0);
    }

    // a letter the machine's font is still working on comes back as nothing or as a question mark
    private static bool HasLetters(FontSet font, string words)
    {
        foreach (var rune in words.EnumerateRunes())
        {
            if (System.Text.Rune.IsWhiteSpace(rune))
                continue;
            if (!font.TryGetGlyph(rune.Value, MeasureSize, out _, out _, out var from) || from == null
                || !from.TryGetGlyph(rune.Value, MeasureSize, out _, out _))
                return false;
        }
        return true;
    }

    private static float Widest(FontSet font, string words, float width, out int lines)
    {
        Shaper.Shape(font, words, MeasureSize, width > 0f, width);
        lines = Shaper.Lines.Count;
        return Shaper.MaxLineWidth;
    }

    private static float Narrowest(FontSet font, string words, float from, int lines)
    {
        float best = from;
        for (float width = from / lines; width < from; width += MathF.Max(from * 0.04f, 1f))
        {
            float wide = Widest(font, words, width, out int took);
            if (took <= lines)
                return MathF.Min(best, wide);
        }
        return best;
    }
}
