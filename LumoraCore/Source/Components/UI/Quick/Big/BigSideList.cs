// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// on a narrow page the rows go on top side by side instead of in a column - xlinka
internal sealed class BigSideList
{
    public const float Width = 214f;
    public const float FoldUnder = 760f;
    private const float RowHeight = 38f;
    private const float UnderHeight = 32f;
    private const float RowGap = 4f;
    // a low window squeezes the rows down to this before they scroll, a row out of sight looks like it doesnt exist
    private const float RowLeast = 30f;
    private const float GapLeast = 2f;
    private const float Side = 10f;
    private const float Top = 14f;
    private const float Icon = 17f;
    private const float ButtonHeight = 32f;
    private const float FoldedCell = 112f;
    private const float FoldedHeight = 36f;
    private const float FoldedGap = 6f;

    private sealed class Row
    {
        public int Id;
        public Slot Slot = null!;
        public RoundedPanel Plate = null!;
        public Image Glyph = null!;
        public Text Word = null!;
        public Text Count = null!;
        public bool Hovered;
        public bool Shown = true;
        // a sub page of the row above, indented and without a picture
        public bool Under;
    }

    public readonly Slot Content;
    private readonly Dashboard _dash;
    private readonly Slot _side;
    private readonly RectTransform _viewport;
    private readonly Slot _rows;
    private readonly RectTransform _rowsRect;
    private readonly Slot _rule;
    private readonly color _hue;
    private readonly Action<int> _pick;
    private readonly List<Row> _list = new();
    private Slot? _button;
    private Image? _buttonGlyph;
    private Text? _buttonWord;
    private int _selected = -1;
    private float _laidWidth = -1f;
    private float _laidHeight;

    public bool Folded { get; private set; }
    public int Selected => _selected;
    public Slot? ButtonSlot => _button;

    public BigSideList(Dashboard dash, Slot root, in color hue, Action<int> pick)
    {
        _dash = dash;
        _hue = hue;
        _pick = pick;
        _side = SettingsUI.Child(root, "Side", float2.Zero, new float2(0f, 1f), float2.Zero, new float2(Width, 0f));
        var viewport = SettingsUI.Fill(_side, "Viewport", 0f, Top, 0f, Top - 2f);
        viewport.AttachComponent<Mask>().ShowShape.Value = false;
        var scroll = viewport.AttachComponent<ScrollRect>();
        scroll.ScrollSensitivity.Value = new float2(1f, 1f);
        _viewport = SettingsUI.Rect(viewport);
        _rows = SettingsUI.Child(viewport, "Rows", new float2(0f, 1f), new float2(1f, 1f), new float2(0f, -RowHeight), float2.Zero);
        _rowsRect = SettingsUI.Rect(_rows);
        if (Canvas.ScrollRenderOffset)
            _rows.AttachComponent<DrawBatchRoot>().ScrollContent = true;
        scroll.Content.Target = _rowsRect;
        _rule = SettingsUI.Child(root, "SideRule", float2.Zero, float2.Zero, float2.Zero, float2.Zero);
        _rule.AttachComponent<Image>().Tint.Value = BigPaint.Rule;
        Content = SettingsUI.Fill(root, "Content", Width + 1f);
    }

    public void Add(int id, string icon, in LocaleText word, bool under = false)
    {
        var slot = SettingsUI.Child(_rows, "Row" + id, new float2(0f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero);
        slot.AttachComponent<DrawBatchRoot>();
        var row = new Row { Id = id, Slot = slot, Under = under };
        row.Plate = SettingsUI.Panel(slot, color.Transparent, color.Transparent, 9f);
        row.Glyph = GlyphAt(slot, icon, 12f, Icon);
        if (under)
            row.Glyph.Slot.ActiveSelf.Value = false;
        row.Word = SettingsUI.Label(slot, "Word", _dash.FontSemibold.Target ?? _dash.Font.Target, under ? DashTheme.FontSmall : 14f, DashTheme.TextDim, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(12f + Icon + 10f, 0f), new float2(-40f, 0f)).Shrinks();
        row.Word.HitTarget.Value = false;
        LocaleTextRegistry.Bind(row.Word, word);
        row.Count = SettingsUI.Label(slot, "Count", _dash.Font.Target, 12f, DashTheme.TextMuted, TextHorizontalAlignment.Right,
            new float2(1f, 0f), new float2(1f, 1f), new float2(-44f, 0f), new float2(-12f, 0f));
        row.Count.HitTarget.Value = false;
        var button = slot.AttachComponent<RoundedButton>();
        button.CornerRadius.Value = 9f;
        button.Clicked += (_, _) => _pick(id);
        button.HoverEntered += _ => { row.Hovered = true; Paint(row); };
        button.HoverExited += _ => { row.Hovered = false; Paint(row); };
        _list.Add(row);
        Paint(row);
        _laidWidth = -1f;
    }

    // loud = painted in its own colour, for the main action
    public void AddButton(string icon, in LocaleText word, in color hue, Action press, bool loud = false)
    {
        _button = SettingsUI.Child(_side, "Button", float2.Zero, new float2(1f, 0f),
            new float2(Side, Top), new float2(-Side, Top + ButtonHeight));
        _button.AttachComponent<DrawBatchRoot>();
        var (rest, over, rim) = loud ? (BigPaint.On(hue), BigPaint.On(hue, hovered: true), BigPaint.OnRim(hue))
            : (DashTheme.Surface, DashTheme.SurfaceHover, BigPaint.CardRim);
        var plate = SettingsUI.Panel(_button, rest, rim, DashTheme.RadiusControl);
        _buttonGlyph = GlyphAt(_button, icon, 12f, 14f);
        _buttonGlyph.Tint.Value = loud ? DashTheme.Text : hue;
        _buttonWord = SettingsUI.Label(_button, "Word", _dash.FontSemibold.Target ?? _dash.Font.Target, DashTheme.FontSmall, DashTheme.Text, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(34f, 0f), new float2(-10f, 0f)).Shrinks();
        _buttonWord.HitTarget.Value = false;
        LocaleTextRegistry.Bind(_buttonWord, word);
        var button = _button.AttachComponent<RoundedButton>();
        button.CornerRadius.Value = DashTheme.RadiusControl;
        button.Clicked += (_, _) => press();
        button.HoverEntered += _ => SettingsUI.SetFill(plate, over);
        button.HoverExited += _ => SettingsUI.SetFill(plate, rest);
        _laidWidth = -1f;
    }

    private Image GlyphAt(Slot host, string icon, float left, float size)
    {
        var slot = SettingsUI.Child(host, "Glyph", new float2(0f, 0.5f), new float2(0f, 0.5f), new float2(left, -size * 0.5f), new float2(left + size, size * 0.5f));
        var image = slot.AttachComponent<Image>();
        image.Texture.Target = _dash.IconProvider(icon);
        image.PreserveAspect.Value = true;
        image.HitTarget.Value = false;
        image.Tint.Value = DashTheme.TextDim;
        return image;
    }

    public Slot? SlotOf(int id) => _list.Find(r => r.Id == id)?.Slot;

    public string WordOf(int id) => _list.Find(r => r.Id == id)?.Word.Content.Value ?? string.Empty;

    public string CountOf(int id) => _list.Find(r => r.Id == id)?.Count.Content.Value ?? string.Empty;

    // -1 lights none
    public void Select(int id)
    {
        if (_selected == id)
            return;
        _selected = id;
        foreach (var row in _list)
            Paint(row);
    }

    // null or 0 leaves the number off
    public void SetCount(int id, int? count)
    {
        var row = _list.Find(r => r.Id == id);
        if (row != null)
            ListingStyle.SetText(row.Count, count is > 0 ? count > 999 ? "999+" : count.Value.ToString() : string.Empty);
    }

    public void SetShown(int id, bool shown)
    {
        var row = _list.Find(r => r.Id == id);
        if (row == null || row.Shown == shown)
            return;
        row.Shown = shown;
        ListingStyle.SetActive(row.Slot, shown);
        float width = _laidWidth;
        _laidWidth = -1f;
        if (width > 0f)
            Layout(width, _laidHeight);
    }

    private void Paint(Row row)
    {
        bool on = row.Id == _selected;
        SettingsUI.SetPaint(row.Plate, on ? BigPaint.On(_hue, row.Hovered) : row.Hovered ? DashTheme.Surface : color.Transparent,
            on ? BigPaint.OnRim(_hue) : color.Transparent);
        SettingsUI.SetTint(row.Glyph, on ? _hue : row.Hovered ? BigPaint.RowWord : BigPaint.RowGlyph);
        ListingStyle.SetTextColor(row.Word, on || row.Hovered ? DashTheme.Text : BigPaint.RowWord);
    }

    public bool Layout(float width, float height)
    {
        if (width <= 1f || MathF.Abs(width - _laidWidth) < 0.5f && MathF.Abs(height - _laidHeight) < 0.5f)
            return false;
        _laidWidth = width;
        _laidHeight = height;
        Folded = width < FoldUnder;
        if (Folded)
            LayFolded(width);
        else
            LayColumn();
        return true;
    }

    // 0 = the rows have all the room they want, 1 = as close as they go
    private float Squeeze(float room)
    {
        float wanted = 4f - RowGap, least = 4f - GapLeast;
        foreach (var row in _list)
        {
            if (!row.Shown)
                continue;
            wanted += (row.Under ? UnderHeight : RowHeight) + RowGap;
            least += RowLeast + GapLeast;
        }
        return room <= 0f || wanted <= room ? 0f : System.Math.Clamp((wanted - room) / (wanted - least), 0f, 1f);
    }

    private void LayColumn()
    {
        SettingsUI.SetAnchors(SettingsUI.Rect(_side), float2.Zero, new float2(0f, 1f));
        SettingsUI.SetOffsets(SettingsUI.Rect(_side), float2.Zero, new float2(Width, 0f));
        float foot = _button == null ? Top : Top + ButtonHeight + 8f;
        SettingsUI.SetOffsets(_viewport, new float2(0f, foot), new float2(0f, -(Top - 2f)));
        float squeeze = Squeeze(_laidHeight - foot - (Top - 2f));
        float gap = RowGap - (RowGap - GapLeast) * squeeze;
        float top = 2f;
        foreach (var row in _list)
        {
            if (!row.Shown)
                continue;
            var rect = SettingsUI.Rect(row.Slot);
            float tall = row.Under ? UnderHeight - (UnderHeight - RowLeast) * squeeze : RowHeight - (RowHeight - RowLeast) * squeeze;
            SettingsUI.SetAnchors(rect, new float2(0f, 1f), new float2(1f, 1f));
            SettingsUI.SetOffsets(rect, new float2(Side, -(top + tall)), new float2(-Side, -top));
            SettingsUI.SetOffsets(SettingsUI.Rect(row.Word.Slot), new float2(12f + Icon + 10f, 0f), new float2(row.Under ? -10f : -42f, 0f));
            ListingStyle.SetActive(row.Count.Slot, !row.Under);
            top += tall + gap;
        }
        SettingsUI.SetOffsets(_rowsRect, new float2(0f, -(top - gap + 2f)), float2.Zero);
        if (_button != null)
        {
            SettingsUI.SetAnchors(SettingsUI.Rect(_button), float2.Zero, new float2(1f, 0f));
            SettingsUI.SetOffsets(SettingsUI.Rect(_button), new float2(Side, Top), new float2(-Side, Top + ButtonHeight));
        }
        SettingsUI.SetAnchors(SettingsUI.Rect(_rule), float2.Zero, new float2(0f, 1f));
        SettingsUI.SetOffsets(SettingsUI.Rect(_rule), new float2(Width, 0f), new float2(Width + 1f, 0f));
        SettingsUI.SetOffsets(SettingsUI.Rect(Content), new float2(Width + 1f, 0f), float2.Zero);
    }

    // sub pages make too many rows for even cells, so each one is as wide as its word then
    private float[]? OwnWidths(float room, out int lines)
    {
        lines = 1;
        if (_button != null || !_list.Exists(r => r.Shown && r.Under))
            return null;
        var widths = new float[_list.Count];
        float x = 0f;
        for (int i = 0; i < widths.Length; i++)
        {
            var row = _list[i];
            if (!row.Shown)
                continue;
            widths[i] = MathF.Min(room, MathF.Ceiling(BigAction.Letters(row.Word.Content.Value) * row.Word.Size.Value / DashTheme.FontSmall) + (row.Under ? 26f : 12f + Icon + 7f + 14f));
            if (x > 0f && x + widths[i] > room)
            {
                lines++;
                x = 0f;
            }
            x += widths[i] + FoldedGap;
        }
        return widths;
    }

    private void LayFolded(float width)
    {
        int count = _button == null ? 0 : 1;
        foreach (var row in _list)
            count += row.Shown ? 1 : 0;
        float room = width - Side * 2f;
        float least = FoldedCell;
        foreach (var row in _list)
            least = row.Shown && !row.Under ? MathF.Max(least, BigAction.Letters(row.Word.Content.Value) * BigWords.Least / DashTheme.FontSmall + 12f + Icon + 7f + 6f) : least;
        int columns = System.Math.Clamp((int)((room + FoldedGap) / (least + FoldedGap)), 1, System.Math.Max(1, count));
        // evens the lines out, seven cells on a line of six would leave one alone underneath
        int lines = (count + columns - 1) / columns;
        columns = (count + lines - 1) / lines;
        float cell = (room - FoldedGap * (columns - 1)) / columns;
        var widths = OwnWidths(room, out int ownLines);
        if (widths != null)
            lines = ownLines;
        float height = lines * FoldedHeight + (lines - 1) * FoldedGap + 4f;
        int at = 0;
        void Place(Slot slot)
        {
            float x = Side + at % columns * (cell + FoldedGap);
            float y = 2f + at / columns * (FoldedHeight + FoldedGap);
            SettingsUI.Place(slot, x, y, cell, FoldedHeight);
            at++;
        }
        float left = 0f;
        int line = 0;
        for (int i = 0; i < _list.Count; i++)
        {
            var row = _list[i];
            if (!row.Shown)
                continue;
            if (widths == null)
            {
                Place(row.Slot);
            }
            else
            {
                if (left > 0f && left + widths[i] > room)
                {
                    left = 0f;
                    line++;
                }
                SettingsUI.Place(row.Slot, Side + left, 2f + line * (FoldedHeight + FoldedGap), widths[i], FoldedHeight);
                left += widths[i] + FoldedGap;
            }
            SettingsUI.SetOffsets(SettingsUI.Rect(row.Word.Slot), new float2(row.Under ? 12f : 12f + Icon + 7f, 0f), new float2(-6f, 0f));
            ListingStyle.SetActive(row.Count.Slot, false);
        }
        SettingsUI.SetAnchors(SettingsUI.Rect(_side), new float2(0f, 1f), new float2(1f, 1f));
        SettingsUI.SetOffsets(SettingsUI.Rect(_side), new float2(0f, -(height + 16f)), float2.Zero);
        SettingsUI.SetOffsets(_viewport, new float2(0f, 6f), new float2(0f, -10f));
        SettingsUI.SetOffsets(_rowsRect, new float2(0f, -height), float2.Zero);
        if (_button != null)
        {
            float x = Side + at % columns * (cell + FoldedGap);
            float y = 12f + at / columns * (FoldedHeight + FoldedGap);
            SettingsUI.Place(_button, x, y, cell, FoldedHeight);
        }
        SettingsUI.SetAnchors(SettingsUI.Rect(_rule), new float2(0f, 1f), new float2(1f, 1f));
        SettingsUI.SetOffsets(SettingsUI.Rect(_rule), new float2(0f, -(height + 17f)), new float2(0f, -(height + 16f)));
        SettingsUI.SetOffsets(SettingsUI.Rect(Content), float2.Zero, new float2(0f, -(height + 17f)));
    }
}
