// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;

namespace Lumora.Core.Components.UI;

internal readonly record struct SettingsRowWords(float Label, float Hint)
{
    public float Height => Label + (Hint > 0f ? SettingsMetrics.WordGap + Hint : 0f);
}

// Stacked = the control goes under the words
internal readonly record struct SettingsRowPlan(bool Stacked, float Words, float Control);

// measures text and splits the width for a list of setting rows
internal sealed class SettingsRowFit
{
    private const float Unmeasured = 900f;
    private const int MostKept = 4000;

    private static readonly TextShaper Shaper = new();

    private readonly Dictionary<(FontSet, string, float, float), (int Count, float Width)> _lines = new();
    private readonly Dictionary<(FontSet, string, float), float> _widths = new();
    // the fonts measured with and the CacheGeneration each was at. a script the shipped font lacks comes in later from
    // this machine's own fonts, and anything measured before that is bloody wrong - xlinka
    private readonly List<(FontSet Set, int Generation)> _fonts = new();
    private bool _stale;
    private IAssetProvider<FontSet>? _awaitedFont;

    // goes up when the fonts measure differently than before, for anything worked out from them and kept
    public int Measures { get; private set; }

    public float Width { get; private set; }
    public bool Measured => Width > 0f;

    public Func<ListingItem, float>? IndentOf { get; set; }

    // small text line height, from the font at the last measure
    public float LineHeight { get; private set; } = SettingsMetrics.HintHeight;

    public float Inner => (Measured ? Width : Unmeasured) - SettingsMetrics.RowInset * 2f;

    // true when a control that fills the column goes under the words
    public bool Stacked => Stacks(0f);

    public float ControlWidth => Stacked ? Inner
        : MathF.Min(SettingsMetrics.Column, Inner - SettingsMetrics.Between - SettingsMetrics.WordsLeast);

    // own = width the control needs, 0 = fills the column, below 0 = no control. also stacks when one word is too long
    // for its side
    public SettingsRowPlan Plan(SettingsFonts fonts, ListingItem item, float own)
    {
        float indent = IndentOf?.Invoke(item) ?? 0f, words = WordsWidth(own) - indent;
        bool stacked = Stacks(own) || own >= 0f && !Fits(fonts.Medium, item.Label, SettingsMetrics.RowLabelSize, words);
        return new SettingsRowPlan(stacked, stacked ? Inner - indent : words,
            own > 0f ? own : stacked ? Inner - indent : ControlWidth);
    }

    private bool Stacks(float own) => own < 0f ? false
        : own == 0f ? Inner - SettingsMetrics.Between - SettingsMetrics.ColumnLeast < SettingsMetrics.WordsLeast
        : Inner - SettingsMetrics.Between - own < 130f;

    public float WordsWidth(float own)
    {
        if (own < 0f || Stacks(own))
            return Inner;
        if (own == 0f)
            return Inner - SettingsMetrics.Between - ControlWidth;
        float free = Inner - SettingsMetrics.Between - own;
        return MathF.Min(free, MathF.Max(Inner - SettingsMetrics.Between - SettingsMetrics.Column, SettingsMetrics.WordsWide));
    }

    public SettingsRowWords Words(SettingsFonts fonts, string label, string hint, float width)
        => new(Block(fonts.Medium, label, SettingsMetrics.RowLabelSize, width), Block(fonts.Body, hint, SettingsMetrics.RowHintSize, width));

    // height of the text wrapped at that width
    public float Block(IAssetProvider<FontSet>? font, string text, float size, float width)
        => MathF.Ceiling(MeasureLines(font, text, size, width) * LineOf(font, size));

    public static float LineOf(IAssetProvider<FontSet>? font, float size)
        => font?.Asset is { IsValid: true } set && set.GetLineHeight(size) is > 0f and var line ? line : size * 1.2f;

    public float RowHeight(in SettingsRowWords words, float control, float own, bool stacked)
        => stacked
            ? SettingsMetrics.RowPad * 2f + words.Height + SettingsMetrics.StackGap + control
            : MathF.Max(SettingsMetrics.RowHeight, MathF.Max(words.Height, own < 0f ? 0f : control) + SettingsMetrics.RowPad * 2f);

    // false when one word of it is wider than that, the name of a site say
    public bool Fits(IAssetProvider<FontSet>? font, string text, float size, float width)
        => string.IsNullOrEmpty(text) || Shape(font, text, size, width).Width <= width + 0.5f;

    public int MeasureLines(IAssetProvider<FontSet>? font, string text, float size, float width)
        => string.IsNullOrEmpty(text) ? 0 : Shape(font, text, size, width).Count;

    // shaping goes through the font server so main thread only, an unloaded font is a guess till it loads - xlinka
    private (int Count, float Width) Shape(IAssetProvider<FontSet>? font, string text, float size, float width)
    {
        var set = font?.Asset;
        if (set == null || !set.IsValid)
        {
            _awaitedFont = font;
            return (width <= 0f ? 1 : System.Math.Max(1, (int)MathF.Ceiling(GuessWidth(text, size) * 1.05f / width)), 0f);
        }
        if (width <= 0f)
            return (1, 0f);
        if (size == DashTheme.FontSmall && set.GetLineHeight(size) is > 0f and var line)
            LineHeight = line;
        // a page of rows is measured every time it opens, the words on it hardly ever change
        if (_lines.TryGetValue((set, text, size, width), out var known))
            return known;
        Follow(set);
        TextShaper.RequestGlyphs(set, text, size);
        Shaper.Shape(set, text, size, true, width);
        if (_lines.Count >= MostKept)
            _lines.Clear();
        return _lines[(set, text, size, width)] = (System.Math.Max(Shaper.Lines.Count, 1), Shaper.MaxLineWidth);
    }

    // one line at its own width. a guess until the font is in, then the rows are measured again
    public float MeasureWidth(IAssetProvider<FontSet>? font, string text, float size)
    {
        if (string.IsNullOrEmpty(text))
            return 0f;
        var set = font?.Asset;
        if (set == null || !set.IsValid)
        {
            _awaitedFont = font;
            return GuessWidth(text, size);
        }
        if (_widths.TryGetValue((set, text, size), out float known))
            return known;
        Follow(set);
        TextShaper.RequestGlyphs(set, text, size);
        Shaper.Shape(set, text, size, false, 0f);
        if (_widths.Count >= MostKept)
            _widths.Clear();
        return _widths[(set, text, size)] = MathF.Ceiling(Shaper.MaxLineWidth);
    }

    private void Follow(FontSet set)
    {
        foreach (var font in _fonts)
        {
            if (ReferenceEquals(font.Set, set))
                return;
        }
        _fonts.Add((set, set.CacheGeneration));
    }

    private bool FontsMoved()
    {
        bool moved = false;
        for (int i = _fonts.Count - 1; i >= 0; i--)
        {
            var (set, seen) = _fonts[i];
            int now = set.IsValid ? set.CacheGeneration : -1;
            if (now == seen)
                continue;
            moved = true;
            if (now < 0)
                _fonts.RemoveAt(i);
            else
                _fonts[i] = (set, now);
        }
        return moved;
    }

    // close enough that a row opened before the font is loaded lands near its final height
    private static float GuessWidth(string text, float size)
    {
        float width = 0f;
        foreach (char c in text)
            width += c >= 0x1100 ? size * 0.95f : size * 0.52f;
        return width;
    }

    private float _textScale = 1f;

    public bool UpdateTextScale()
    {
        if (_textScale == EngineSettings.TextScale) return false;
        _textScale = EngineSettings.TextScale;
        _lines.Clear();
        _widths.Clear();
        Measures++;
        MarkStale();
        return true;
    }

    public void MarkStale() => _stale = true;

    // true when rows need re-measuring
    public bool Update(float width)
    {
        // floor fractional widths so measurement never exceeds the viewport - xlinka
        width = MathF.Floor(width);
        bool changed = width > 0f && width != Width;
        if (changed)
            Width = width;
        if (_awaitedFont != null && _awaitedFont.Asset is { IsValid: true })
        {
            _awaitedFont = null;
            _stale = true;
            Measures++;
        }
        if (FontsMoved())
        {
            _lines.Clear();
            _widths.Clear();
            _stale = true;
            Measures++;
        }
        if (!changed && !_stale)
            return false;
        _stale = false;
        return true;
    }
}
