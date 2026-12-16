// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Text;
using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// words that fit their usual places stay there. when one wraps past its place the three get stacked instead, each as
// tall as it turned out, and all of them shrink a bit at a time until the stack fits inside the round hub - xlinka
internal sealed class ContextMenuHub
{
    // a lines usual place. Size is the largest it draws at, Smallest the least before something else has to give
    public readonly record struct Place(float Y, float Width, float Height, float Size, float Smallest);

    public static readonly Place Title = new(34f, 91f, 15.5f, 12f, 10.6f);
    public static readonly Place Label = new(1f, 113f, 50f, 20f, 14f);
    public static readonly Place Detail = new(-33f, 91f, 17f, 13f, 11f);

    public const float LineSpacing = 0.9f;

    // radius the words stay inside of
    private const float Round = 62f;
    private const float Gap = 3f;
    private const int Steps = 12;
    private const int MostLines = 4;
    // smallest sizes while stacked, both go under their usual Smallest so more lines fit
    private const float SmallLabel = 12f;
    private const float SmallDetail = 10.6f;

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

        TitleSpot = Usual(Title);
        LabelSpot = Usual(Label);
        DetailSpot = Usual(Detail);
        if (font is not { IsValid: true } || (Fits(font, title, Title) && Fits(font, label, Label) && Fits(font, detail, Detail)))
            return true;
        Stack(font);
        return true;
    }

    private static Spot Usual(in Place place)
        => new() { Y = place.Y, Width = place.Width, Height = place.Height, Size = place.Size, Smallest = place.Smallest };

    private bool Fits(FontSet font, string words, in Place place)
        => words.Length == 0 || Measure(font, words, place.Smallest, place.Width, out float wide) <= place.Height * 1.001f && wide <= place.Width * 1.001f;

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

    private void Stack(FontSet font)
    {
        for (int step = 0; step <= Steps; step++)
        {
            float small = step / (float)Steps;
            // the page name matters least of the three so it shrinks first
            float title = Between(Title.Size, Title.Smallest, MathF.Min(1f, small * 2f));
            float label = Between(Label.Size, SmallLabel, small);
            float detail = Between(Detail.Size, SmallDetail, small);
            if (Try(font, title, label, detail, last: step == Steps))
                return;
        }
    }

    private static float Between(float from, float to, float share) => from + (to - from) * share;

    private bool Try(FontSet font, float titleSize, float labelSize, float detailSize, bool last)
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
            if (_title.Length > 0 && titleSize <= Title.Smallest + 0.01f)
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
        if ((full > room || !words || (!named && titleSize > Title.Smallest + 0.01f)) && !last)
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
        label.Width = MathF.Min(Label.Width + 6f, Chord(labelTop, labelTop - labelTall));
        detail.Height = detailTall;
        detail.Y = -top + detailTall * 0.5f;
        detail.Width = Chord(-top + detailTall, -top);
    }

    // line spacing is tighter than the font is tall and the box clips, so add room for the tail of a g on the last line
    private static Spot Put(Spot spot, float size, bool cut)
    {
        spot.Height += size * 0.26f;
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
