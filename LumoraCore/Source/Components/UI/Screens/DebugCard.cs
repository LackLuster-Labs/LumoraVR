// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Globalization;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// one section of the debug page. long values get a line of their own on top, the rest share lines as even as
// they go - xlinka
internal sealed class DebugCard
{
    public const float LabelHeight = 25f;
    private const float CellHeight = 54f;
    private const float CellLeast = 142f;
    private const float Pad = 16f;

    private sealed class Cell
    {
        public Slot Slot = null!;
        public Text Value = null!;
        public Image Across = null!;
        public Image Down = null!;
        public bool Wide;
    }

    public readonly Slot Slot;
    private readonly Dashboard _dash;
    private readonly Slot _card;
    private readonly List<Cell> _cells = new();

    public bool Shown { get; private set; } = true;
    public float Height { get; private set; }

    public DebugCard(Dashboard dash, Slot host, string name, in LocaleText label)
    {
        _dash = dash;
        Slot = SettingsUI.Child(host, name, new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero);
        var words = SettingsUI.Label(Slot, "Label", dash.FontSemibold.Target ?? dash.Font.Target, DashTheme.FontSmall, DashTheme.TextDim,
            TextHorizontalAlignment.Left, new float2(0f, 1f), float2.One, new float2(2f, -18f), float2.Zero);
        words.HitTarget.Value = false;
        LocaleTextRegistry.Bind(words, label);
        _card = SettingsUI.Fill(Slot, "Card", 0f, 0f, 0f, LabelHeight);
        _card.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(_card, BigPaint.Card, BigPaint.CardRim, DashTheme.RadiusCard);
    }

    public int Add(string name, in LocaleText label, bool wide = false, bool mono = false)
    {
        var top = new float2(0f, 1f);
        var slot = SettingsUI.Child(_card, name, top, top, float2.Zero, float2.Zero);
        var caption = SettingsUI.Label(slot, "Name", _dash.Font.Target, DashTheme.FontLabel, DashTheme.TextDim, TextHorizontalAlignment.Left,
            top, float2.One, new float2(Pad, -25f), new float2(-8f, -9f)).Shrinks();
        caption.HitTarget.Value = false;
        LocaleTextRegistry.Bind(caption, label);
        var font = mono ? _dash.FontMono.Target ?? _dash.Font.Target : _dash.FontSemibold.Target ?? _dash.Font.Target;
        var value = SettingsUI.Label(slot, "Value", font, mono ? DashTheme.FontSmall : 16f, DashTheme.Text, TextHorizontalAlignment.Left,
            top, float2.One, new float2(Pad, -47f), new float2(-8f, -25f)).Shrinks();
        value.HitTarget.Value = false;
        _cells.Add(new Cell { Slot = slot, Value = value, Wide = wide, Across = Line(slot, true), Down = Line(slot, false) });
        return _cells.Count - 1;
    }

    private static Image Line(Slot cell, bool across)
    {
        var line = SettingsUI.Child(cell, across ? "Across" : "Down", new float2(0f, across ? 1f : 0f), new float2(across ? 1f : 0f, 1f),
            new float2(0f, across ? -1f : 10f), new float2(across ? 0f : 1f, across ? 0f : -10f)).AttachComponent<Image>();
        line.Tint.Value = BigPaint.Rule;
        line.HitTarget.Value = false;
        return line;
    }

    // true when there is something new to draw
    public bool Set(int cell, string value, in color ink)
    {
        var text = _cells[cell].Value;
        if (text.Content.Value == value && text.Color.Value.Equals(ink))
            return false;
        ListingStyle.SetText(text, value);
        ListingStyle.SetTextColor(text, ink);
        return true;
    }

    public bool Set(int cell, string value) => Set(cell, value, DashTheme.Text);

    public bool Set(int cell, long value) => Set(cell, value.ToString(CultureInfo.InvariantCulture));

    public bool SetShown(bool shown)
    {
        if (Shown == shown)
            return false;
        Shown = shown;
        ListingStyle.SetActive(Slot, shown);
        return true;
    }

    public void Lay(float left, float top, float width)
    {
        int wides = 0;
        foreach (var cell in _cells)
            wides += cell.Wide ? 1 : 0;
        int small = _cells.Count - wides;
        int columns = System.Math.Clamp((int)(width / CellLeast), 1, System.Math.Max(1, small));
        int lines = (small + columns - 1) / columns;
        if (lines > 0)
            columns = (small + lines - 1) / lines;
        float each = width / columns;
        int wide = 0;
        int at = 0;
        foreach (var cell in _cells)
        {
            int column = cell.Wide ? 0 : at % columns;
            int line = cell.Wide ? wide++ : wides + at++ / columns;
            SettingsUI.Place(cell.Slot, column * each, line * CellHeight, cell.Wide ? width : each, CellHeight);
            ListingStyle.SetActive(cell.Across.Slot, line > 0);
            ListingStyle.SetActive(cell.Down.Slot, column > 0);
        }
        Height = LabelHeight + (wides + lines) * CellHeight;
        SettingsUI.Place(Slot, left, top, width, Height);
    }
}
