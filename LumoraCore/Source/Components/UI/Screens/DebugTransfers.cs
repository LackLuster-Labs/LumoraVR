// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// rows are kept and filled again, the list changes four times a second while a world loads - xlinka
internal sealed class DebugTransfers
{
    private const float RowHeight = 34f;
    private const float PercentWidth = 44f;
    private const float SizeWidth = 130f;
    private const float NameWidth = 130f;
    private const float Pad = 16f;
    private const float Bar = 6f;

    private sealed class Row
    {
        public Slot Slot = null!;
        public Image Way = null!;
        public Text Name = null!;
        public RectTransform Fill = null!;
        public Text Percent = null!;
        public Text Size = null!;
    }

    public readonly Slot Slot;
    private readonly Dashboard _dash;
    private readonly List<Row> _rows = new();
    private int _used;

    public float Height => Shown * RowHeight;
    public int Shown { get; private set; }

    public DebugTransfers(Dashboard dash, Slot host, string name)
    {
        _dash = dash;
        Slot = SettingsUI.Child(host, name, new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero);
        Slot.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(Slot, BigPaint.Card, BigPaint.CardRim, DashTheme.RadiusCard);
        Slot.ActiveSelf.Value = false;
    }

    public void Begin() => _used = 0;

    public void Add(bool upload, string name, float fraction, string size)
    {
        var row = _used < _rows.Count ? _rows[_used] : NewRow();
        _used++;
        fraction = System.Math.Clamp(fraction, 0f, 1f);
        var icon = _dash.IconProvider(upload ? "up" : "save");
        if (!ReferenceEquals(row.Way.Texture.Target, icon))
            row.Way.Texture.Target = icon;
        SettingsUI.SetTint(row.Way, ActionColour.Of(upload ? ActionColour.Friends : ActionColour.Worlds));
        ListingStyle.SetText(row.Name, name);
        SettingsUI.SetAnchors(row.Fill, float2.Zero, new float2(fraction, 1f));
        ListingStyle.SetText(row.Percent, (int)(fraction * 100f) + "%");
        ListingStyle.SetText(row.Size, size);
    }

    // true when it got longer or shorter
    public bool End()
    {
        for (int i = 0; i < _rows.Count; i++)
            ListingStyle.SetActive(_rows[i].Slot, i < _used);
        bool moved = Shown != _used;
        Shown = _used;
        ListingStyle.SetActive(Slot, Shown > 0);
        return moved;
    }

    private Row NewRow()
    {
        float top = _rows.Count * RowHeight;
        var slot = SettingsUI.Child(Slot, "Row" + _rows.Count, new float2(0f, 1f), float2.One, new float2(0f, -(top + RowHeight)), new float2(0f, -top));
        if (_rows.Count > 0)
        {
            var line = SettingsUI.Child(slot, "Line", new float2(0f, 1f), float2.One, new float2(0f, -1f), float2.Zero).AttachComponent<Image>();
            line.Tint.Value = BigPaint.Rule;
            line.HitTarget.Value = false;
        }
        var left = new float2(0f, 0.5f);
        var right = new float2(1f, 0f);
        float name = Pad + 24f;
        float percent = Pad + SizeWidth + PercentWidth;
        var row = new Row { Slot = slot };
        row.Way = SettingsUI.Child(slot, "Way", left, left, new float2(Pad, -7f), new float2(Pad + 14f, 7f)).AttachComponent<Image>();
        row.Way.PreserveAspect.Value = true;
        row.Way.HitTarget.Value = false;
        row.Name = Word(slot, "Name", _dash.FontMono.Target ?? _dash.Font.Target, DashTheme.Text, TextHorizontalAlignment.Left,
            float2.Zero, new float2(0f, 1f), name, name + NameWidth);
        row.Size = Word(slot, "Size", _dash.Font.Target, DashTheme.TextDim, TextHorizontalAlignment.Right, right, float2.One, -(Pad + SizeWidth), -Pad);
        row.Percent = Word(slot, "Percent", _dash.FontSemibold.Target ?? _dash.Font.Target, DashTheme.Text, TextHorizontalAlignment.Right, right, float2.One,
            -percent, -(Pad + SizeWidth));
        var track = SettingsUI.Band(slot, "Track", Bar, name + NameWidth + 8f, percent + 8f);
        SettingsUI.Panel(track, DashTheme.SurfaceHover, color.Transparent, Bar * 0.5f);
        var fill = SettingsUI.Fill(track, "Fill");
        SettingsUI.Panel(fill, DashTheme.Accent, color.Transparent, Bar * 0.5f);
        row.Fill = SettingsUI.Rect(fill);
        _rows.Add(row);
        return row;
    }

    private static Text Word(Slot row, string name, IAssetProvider<FontSet>? font, in color ink, TextHorizontalAlignment align,
        in float2 from, in float2 to, float left, float right)
    {
        var text = SettingsUI.Label(row, name, font, 12.5f, ink, align, from, to, new float2(left, 0f), new float2(right, 0f)).Shrinks();
        text.HitTarget.Value = false;
        return text;
    }
}
