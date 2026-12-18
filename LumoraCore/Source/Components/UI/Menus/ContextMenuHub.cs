// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Text;
using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// the page name, the name of whats under the pointer and one line about it, stacked round the middle. all three shrink a bit
// at a time until the stack fits inside the round hub - xlinka
internal sealed class ContextMenuHub
{
    private const float TitleSize = 11.5f, TitleLeast = 10.6f;
    private const float LabelSize = 15.5f, LabelLeast = 12f;
    // a name with nothing over or under it
    private const float AloneSize = 18f;
    private const float DetailSize = 11.6f, DetailLeast = 10.6f;

    public const float LineSpacing = 0.9f;

    // radius the words stay inside of
    private const float Round = ContextMenuRing.Hub - 4f;
    private const float Gap = 3f;
    private const int Steps = 12;
    private const int MostLines = 4;
    // Cut = too long even at the smallest size, ends in an ellipsis
    public struct Spot
    {
        public float Y;
        public float Width;
        public float Height;
        public float Size;
        public float Smallest;
        public bool Cut;
    }

    private readonly TextShaper _shaper = new() { KeepWords = true };
    private FontSet? _font;
    private int _generation;
    private string _title = string.Empty, _label = string.Empty, _detail = string.Empty;
    private bool _known;

    // no room for the page name over a name that has a line of its own, better gone than cut
    public bool NoTitle { get; private set; }

    public Spot TitleSpot;
    public Spot LabelSpot;
    public Spot DetailSpot;

    // false = nothing changed since last time
    public bool Lay(FontSet? font, string title, string label, bool richLabel, string detail)
    {
        int generation = font?.CacheGeneration ?? 0;
        if (richLabel)
            label = Plain(label);
        if (_known && ReferenceEquals(font, _font) && generation == _generation && title == _title && label == _label && detail == _detail)
            return false;
        _known = true;
        _font = font;
        _generation = generation;
        _title = title;
        _label = label;
        _detail = detail;
        NoTitle = false;

        if (font is { IsValid: true })
        {
            if (!Stack(font) && title.Length > 0 && detail.Length > 0)
            {
                NoTitle = true;
                _title = string.Empty;
                Stack(font);
                _title = title;
            }
            return true;
        }
        // nothing to measure with yet
        float over = title.Length > 0 ? 30f : 0f;
        TitleSpot = Put(new Spot { Y = over, Width = 86f, Height = title.Length > 0 ? 14f : 0f }, TitleLeast, cut: true);
        LabelSpot = Put(new Spot { Y = detail.Length > 0 ? 8f : 0f, Width = 104f, Height = 20f }, LabelLeast, cut: false);
        DetailSpot = Put(new Spot { Y = -20f, Width = 90f, Height = 28f }, DetailLeast, cut: true);
        return true;
    }

    private float Measure(FontSet font, string words, float size, float width, out float wide)
    {
        wide = 0f;
        if (words.Length == 0)
            return 0f;
        _shaper.Shape(font, words, size, true, width);
        wide = _shaper.MaxLineWidth;
        return _shaper.Lines.Count * LineHeight(font, size);
    }

    private static float LineHeight(FontSet font, float size)
    {
        float height = font.GetLineHeight(size) * LineSpacing;
        return height > 0f ? height : size;
    }

    // width of the hub circle at whichever edge is further from the middle
    private static float Chord(float top, float bottom)
    {
        float edge = MathF.Min(MathF.Max(MathF.Abs(top), MathF.Abs(bottom)), Round - 1f);
        return 2f * MathF.Sqrt(Round * Round - edge * edge);
    }

    // false when something had to be cut
    private bool Stack(FontSet font)
    {
        for (int step = 0; step <= Steps; step++)
        {
            float small = step / (float)Steps;
            // the page name matters least of the three so it shrinks first
            float title = Between(TitleSize, TitleLeast, MathF.Min(1f, small * 2f));
            float label = Between(_title.Length + _detail.Length == 0 ? AloneSize : LabelSize, LabelLeast, small);
            float detail = Between(DetailSize, DetailLeast, small);
            if (Try(font, title, label, detail, last: step == Steps, out bool whole))
                return whole;
        }
        return false;
    }

    private static float Between(float from, float to, float share) => from + (to - from) * share;

    private bool Try(FontSet font, float titleSize, float labelSize, float detailSize, bool last, out bool whole)
    {
        float titleLine = LineHeight(font, titleSize), labelLine = LineHeight(font, labelSize), detailLine = LineHeight(font, detailSize);
        float titleTall = _title.Length > 0 ? titleLine : 0f;
        float labelTall = labelLine;
        float detailTall = _detail.Length > 0 ? detailLine : 0f;
        Spot title = default, label = default, detail = default;
        bool words = true, named = true;
        // a lines max width depends on its height in the circle and that depends on how tall the others are, so iterate. heights
        // only ever grow in here so it settles
        for (int pass = 0; pass < MostLines * 3; pass++)
        {
            Place3(titleTall, labelTall, detailTall, ref title, ref label, ref detail);
            float was = titleTall + labelTall + detailTall;
            float ran = Measure(font, _title, titleSize, title.Width, out float titleRan);
            named = ran <= titleLine * 1.001f && titleRan <= title.Width * 1.001f;
            // a long page name takes a second line once it cant get smaller, past that its cut
            if (_title.Length > 0 && titleSize <= TitleLeast + 0.01f)
                titleTall = MathF.Max(titleTall, MathF.Min(ran, titleLine * 2f));
            float labelNeeds = Measure(font, _label, labelSize, label.Width, out float labelRan);
            float detailNeeds = Measure(font, _detail, detailSize, detail.Width, out float detailRan);
            labelTall = MathF.Max(labelTall, MathF.Min(labelNeeds, labelLine * MostLines));
            detailTall = MathF.Max(detailTall, MathF.Min(detailNeeds, detailLine * MostLines));
            words = labelRan <= label.Width * 1.001f && detailRan <= detail.Width * 1.001f
                && labelNeeds <= labelTall * 1.001f && detailNeeds <= detailTall * 1.001f;
            if (titleTall + labelTall + detailTall - was < 0.01f)
                break;
        }

        float room = 2f * (Round - 8f);
        float full = Total(titleTall, labelTall, detailTall);
        whole = full <= room && words && named;
        if ((full > room || !words || (!named && titleSize > TitleLeast + 0.01f)) && !last)
            return false;
        bool cut = full > room;
        if (cut)
        {
            // nothing left to shrink. the page name goes back to one line, then the detail gives up lines
            titleTall = MathF.Min(titleTall, titleLine);
            float left = room - Total(titleTall, labelTall, 0f) - Gap;
            detailTall = MathF.Min(detailTall, MathF.Max(detailLine, MathF.Floor(left / detailLine) * detailLine));
            Place3(titleTall, labelTall, detailTall, ref title, ref label, ref detail);
        }
        TitleSpot = Put(title, titleSize, cut: true);
        LabelSpot = Put(label, labelSize, cut: false);
        DetailSpot = Put(detail, detailSize, cut: true);
        return true;
    }

    private static void Place3(float titleTall, float labelTall, float detailTall, ref Spot title, ref Spot label, ref Spot detail)
    {
        float top = Total(titleTall, labelTall, detailTall) * 0.5f;
        title.Height = titleTall;
        title.Y = top - titleTall * 0.5f;
        title.Width = Chord(top, top - titleTall);
        label.Height = labelTall;
        float labelTop = top - titleTall - (titleTall > 0f ? Gap : 0f);
        label.Y = labelTop - labelTall * 0.5f;
        label.Width = Chord(labelTop, labelTop - labelTall);
        detail.Height = detailTall;
        detail.Y = -top + detailTall * 0.5f;
        detail.Width = Chord(-top + detailTall, -top);
    }

    // line spacing is tighter than the font is tall and the box clips, so add room for the tail of a g on the last line
    private static Spot Put(Spot spot, float size, bool cut)
    {
        spot.Height += size * 0.26f;
        // and a hair of width, a word that fits to the last digit gets cut by the text itself
        spot.Width += 0.5f;
        spot.Size = spot.Smallest = size;
        spot.Cut = cut;
        return spot;
    }

    private static float Total(float title, float label, float detail)
        => title + label + detail + (title > 0f ? Gap : 0f) + (detail > 0f ? Gap : 0f);

    private static string Plain(string words)
    {
        if (words.IndexOf('<') < 0)
            return words;
        var plain = new StringBuilder(words.Length);
        int at = 0;
        while (at < words.Length)
        {
            int close = words[at] == '<' ? words.IndexOf('>', at) : -1;
            if (close < 0)
                plain.Append(words[at++]);
            else
                at = close + 1;
        }
        return plain.ToString();
    }
}
