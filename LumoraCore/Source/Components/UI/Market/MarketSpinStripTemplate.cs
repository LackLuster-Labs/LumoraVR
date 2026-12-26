// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI.Market;

internal sealed class MarketSpinStripTemplate : ListingRowTemplate
{
    private const float Pad = 12f;
    private const float Gap = 6f;
    private const float Biggest = 84f;
    private const float Least = 60f;
    private const float NameTall = 20f;
    private const float LineTall = 16f;

    private readonly Dashboard _dash;
    private readonly SettingsFonts _fonts;

    public required SettingsRowFit Fit { get; init; }

    public MarketSpinStripTemplate(Dashboard dash, SettingsFonts fonts)
    {
        _dash = dash;
        _fonts = fonts;
    }

    public override bool UsesRowBackground => false;
    public override bool Joined => true;

    public override void ConfigureRow(Slot row, ListingStyle style)
    {
    }

    private float Width => Fit.Measured ? Fit.Width : 800f;

    // twelve, nine or six frames, whatever fits at a readable size, all of them steps of the same turn
    private int Shown
    {
        get
        {
            foreach (int count in new[] { 12, 9, 6 })
            {
                if ((Width - Pad * 2f - Gap * (count - 1)) / count >= Least)
                    return count;
            }
            return 6;
        }
    }

    private float Frame => System.MathF.Min(Biggest, (Width - Pad * 2f - Gap * (Shown - 1)) / Shown);

    private float ButtonsWidth(MarketSpinStrip strip)
    {
        float wide = 0f;
        foreach (var (word, _, _) in strip.Buttons)
            wide += System.MathF.Ceiling(11f + 15f + 8f + BigAction.Letters(word.Resolve()) + 11f) + 8f;
        return wide;
    }

    private int Lines(MarketSpinStrip strip)
        => System.Math.Max(1, Fit.MeasureLines(_fonts.Body, strip.Detail, DashTheme.FontSmall, Width - Pad * 2f - ButtonsWidth(strip)));

    public override float HeightFor(ListingItem item)
        => Pad + NameTall + (item is MarketSpinStrip strip ? Lines(strip) : 1) * LineTall + 10f + Frame + Pad;

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        SettingsUI.Card(row);
        var corner = new float2(0f, 1f);
        var name = SettingsUI.Label(row, "Name", _fonts.Strong, 15f, DashTheme.Text, TextHorizontalAlignment.Left,
            corner, corner, float2.Zero, float2.Zero).Shrinks();
        var line = SettingsUI.Label(row, "Line", _fonts.Body, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
            corner, corner, float2.Zero, float2.Zero);
        line.WordWrap.Value = true;
        line.VerticalAlignment.Value = TextVerticalAlignment.Top;
        name.HitTarget.Value = line.HitTarget.Value = false;
        return new StripRow { Owner = this, Host = row, Name = name, Line = line };
    }

    private sealed class Cell
    {
        public Slot Slot = null!;
        public RoundedPanel Plate = null!;
        public RawImage Image = null!;
        public Image Glyph = null!;
    }

    internal sealed class StripRow : ListingRow
    {
        public required MarketSpinStripTemplate Owner;
        public required Slot Host;
        public required Text Name;
        public required Text Line;
        private readonly List<Cell> _cells = new();
        private readonly List<BigTool> _tools = new();

        private Cell Make(int index)
        {
            var slot = SettingsUI.Child(Host, "Frame" + index, new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero);
            slot.AttachComponent<DrawBatchRoot>();
            var cell = new Cell { Slot = slot, Plate = SettingsUI.Panel(slot, DashTheme.Field, BigPaint.CardRim, 8f) };
            cell.Image = SettingsUI.Fill(slot, "Image", 1f, 1f, 1f, 1f).AttachComponent<RawImage>();
            cell.Image.CornerRadius.Value = 7f;
            cell.Image.HitTarget.Value = false;
            cell.Glyph = SettingsUI.Child(slot, "Glyph", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f), new float2(-9f, -9f), new float2(9f, 9f)).AttachComponent<Image>();
            cell.Glyph.Texture.Target = Owner._dash.IconProvider("rotate")!;
            cell.Glyph.PreserveAspect.Value = true;
            cell.Glyph.HitTarget.Value = false;
            cell.Glyph.Tint.Value = DashTheme.TextMuted;
            return cell;
        }

        public override void Bind(ListingItem item)
        {
            if (item is not MarketSpinStrip strip)
                return;
            ListingStyle.SetText(Name, strip.Label);
            ListingStyle.SetText(Line, strip.Detail);
            float width = Owner.Width, frame = Owner.Frame;
            int lines = Owner.Lines(strip);
            float buttons = Owner.ButtonsWidth(strip);
            SettingsUI.SetOffsets(SettingsUI.Rect(Name.Slot), new float2(Pad, -(Pad + NameTall)), new float2(width - Pad - buttons, -Pad));
            SettingsUI.SetOffsets(SettingsUI.Rect(Line.Slot), new float2(Pad, -(Pad + NameTall + lines * LineTall)), new float2(width - Pad - buttons, -(Pad + NameTall)));
            while (_tools.Count < strip.Buttons.Count)
            {
                int index = _tools.Count;
                _tools.Add(new BigTool(Owner._dash, Host, strip.Buttons[index].Icon, strip.Buttons[index].Word, ActionColour.Of(ActionColour.PictureSave), () =>
                {
                    if (Item is MarketSpinStrip now && index < now.Buttons.Count)
                        now.Buttons[index].Press();
                }));
            }
            float right = Pad;
            for (int i = _tools.Count - 1; i >= 0; i--)
            {
                bool on = i < strip.Buttons.Count;
                ListingStyle.SetActive(_tools[i].Slot, on);
                if (on)
                {
                    _tools[i].Set(strip.Buttons[i].Word);
                    right += _tools[i].Place(right, Pad, false) + 8f;
                }
            }
            var sheet = strip.Sheet();
            float top = Pad + NameTall + lines * LineTall + 10f;
            float cellUv = 1f / MarketSpinStrip.Columns;
            int shown = Owner.Shown;
            while (_cells.Count < shown)
                _cells.Add(Make(_cells.Count));
            for (int i = shown; i < _cells.Count; i++)
                ListingStyle.SetActive(_cells[i].Slot, false);
            for (int i = 0; i < shown; i++)
            {
                ListingStyle.SetActive(_cells[i].Slot, true);
                var cell = _cells[i];
                // spread over the whole turn, frame 0 is the front
                int index = i * strip.Frames / shown;
                bool made = sheet != null && index < strip.Made;
                SettingsUI.Place(cell.Slot, Pad + i * (frame + Gap), top, frame, frame);
                if (made && !ReferenceEquals(cell.Image.Texture.Target, sheet))
                    cell.Image.Texture.Target = sheet!;
                int column = index % MarketSpinStrip.Columns, line = index / MarketSpinStrip.Columns;
                var uv = new Rect(column * cellUv, 1f - (line + 1) * cellUv, cellUv, cellUv);
                if (!cell.Image.UVRect.Value.Equals(uv))
                    cell.Image.UVRect.Value = uv;
                ListingStyle.SetActive(cell.Image.Slot, made);
                ListingStyle.SetActive(cell.Glyph.Slot, !made);
            }
        }

        public override void Unbind()
        {
        }
    }
}
