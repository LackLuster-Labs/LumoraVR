// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal static class SettingsMetrics
{
    // a row with one line of words. words and control keep RowPad of it free over and under them
    public const float RowHeight = 46f;
    public const float RowPad = 9f;
    public const float RowInset = 16f;
    public const float WordGap = 2f;
    public const float LabelSize = 14f;
    public const float HintSize = 12f;
    public static float RowLabelSize => LabelSize * EngineSettings.TextScale;
    public static float RowHintSize => HintSize * EngineSettings.TextScale;

    // the words get what the controls column leaves. below ColumnLeast and WordsLeast the control goes under them
    public const float Column = 330f;
    public const float ColumnLeast = 240f;
    public const float WordsLeast = 200f;
    public const float Between = 18f;
    // beside a switch or a button the words run on, but not across a whole wide window
    public const float WordsWide = 545f;
    public const float StackGap = 8f;

    public const float ControlHeight = 34f;
    public const float ControlRadius = 9f;
    public const float ValueWidth = 64f;
    public const float ValueGap = 12f;
    public const float SliderBand = 24f;

    // ControlBand = option height in the strip of choices, StripPad = gap to its frame
    public const float ControlBand = 28f;
    public const float StripPad = 3f;
    public const float StripSize = 12.5f;
    public const float SegmentGap = 6f;

    public const float SectionHeight = 24f;
    public const float SectionGap = 10f;
    public const float CardRadius = 12f;

    public const float HintHeight = 15f;
    // labels shrink to this, past that the label column cuts off
    public const float LabelMinSize = 11.5f;
    public const float PanelInset = 14f;

    public const float SidebarWidth = 218f;
}

// three dashboard weights with a fallback chain. a Text with a null font renders NOTHING, not a default face
// without the chain a screen built before bold resolved comes up fucking blank -xlinka
internal sealed class SettingsFonts
{
    public IAssetProvider<FontSet>? Regular;
    public IAssetProvider<FontSet>? Semibold;
    public IAssetProvider<FontSet>? Bold;
    public IAssetProvider<FontSet>? Monospace;

    public IAssetProvider<FontSet>? Body => Regular ?? Semibold ?? Bold;
    public IAssetProvider<FontSet>? Medium => Semibold ?? Regular ?? Bold;
    public IAssetProvider<FontSet>? Strong => Bold ?? Semibold ?? Regular;
    public IAssetProvider<FontSet>? Mono => Monospace ?? Body;
}

// compare before writing, rows rebind ten times a second and an unchanged Sync write still re-meshes the bloody chunk -xlinka
internal static class SettingsUI
{
    public static RectTransform Rect(Slot slot)
        => slot.GetComponent<RectTransform>() ?? slot.AttachComponent<RectTransform>();

    public static Slot Child(Slot parent, string name, in float2 anchorMin, in float2 anchorMax,
        in float2 offsetMin, in float2 offsetMax)
    {
        var slot = parent.AddSlot(name);
        var rect = slot.AttachComponent<RectTransform>();
        rect.AnchorMin.Value = anchorMin;
        rect.AnchorMax.Value = anchorMax;
        rect.OffsetMin.Value = offsetMin;
        rect.OffsetMax.Value = offsetMax;
        return slot;
    }

    public static Slot Fill(Slot parent, string name, float left = 0f, float bottom = 0f, float right = 0f, float top = 0f)
        => Child(parent, name, float2.Zero, float2.One, new float2(left, bottom), new float2(-right, -top));

    public static Slot Band(Slot parent, string name, float height, float left, float right)
        => Child(parent, name, new float2(0f, 0.5f), new float2(1f, 0.5f),
            new float2(left, -height * 0.5f), new float2(-right, height * 0.5f));

    public static Slot Column(Slot parent, string name, float left, float width, float inset = 0f)
        => Child(parent, name, new float2(0f, 0f), new float2(0f, 1f),
            new float2(left, inset), new float2(left + width, -inset));

    public static RoundedPanel Panel(Slot slot, in color fill, in color outline, float radius)
    {
        var panel = slot.GetComponent<RoundedPanel>() ?? slot.AttachComponent<RoundedPanel>();
        panel.Color.Value = fill;
        panel.OutlineColor.Value = outline;
        panel.CornerRadius.Value = radius;
        panel.OutlineThickness.Value = outline.a > 0f ? DashTheme.OutlineWidth : 0f;
        return panel;
    }

    public static Text Label(Slot parent, string name, IAssetProvider<FontSet>? font, float size, in color tint,
        TextHorizontalAlignment align, in float2 anchorMin, in float2 anchorMax, in float2 offsetMin, in float2 offsetMax,
        bool shrinkToFit = false)
    {
        var slot = Child(parent, name, anchorMin, anchorMax, offsetMin, offsetMax);
        var text = slot.AttachComponent<Text>();
        text.Font.Target = font!;
        text.Size.Value = size;
        text.Color.Value = tint;
        text.HorizontalAlignment.Value = align;
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        text.WordWrap.Value = false;
        // too long even at min shrink size so ellipsis instead of running under the next columns control
        text.Ellipsis.Value = true;
        if (shrinkToFit)
        {
            text.AutoSizeHorizontal.Value = true;
            text.AutoSizeFloor.Value = SettingsMetrics.LabelMinSize;
        }
        return text;
    }

    public static Text FillLabel(Slot parent, string name, IAssetProvider<FontSet>? font, float size, in color tint,
        TextHorizontalAlignment align = TextHorizontalAlignment.Center, bool shrinkToFit = false)
        => Label(parent, name, font, size, tint, align, float2.Zero, float2.One, float2.Zero, float2.Zero, shrinkToFit);

    public static CardRow Card(Slot row)
    {
        var card = row.GetComponent<CardRow>() ?? row.AttachComponent<CardRow>();
        card.Color.Value = BigPaint.Card;
        card.RimColor.Value = BigPaint.CardRim;
        card.RuleColor.Value = BigPaint.Rule;
        card.CornerRadius.Value = SettingsMetrics.CardRadius;
        card.GlowColor.Value = BigPaint.On(DashTheme.Accent);
        return card;
    }

    public static void SetCard(CardRow card, in color fill, in color rim)
    {
        if (!card.Color.Value.Equals(fill))
            card.Color.Value = fill;
        if (!card.RimColor.Value.Equals(rim))
            card.RimColor.Value = rim;
    }

    // plain Image is one quad, a 1-unit rounded panel would tessellate corner arcs for nothing
    public static Image Divider(Slot parent, string name, float height = 1f)
    {
        var slot = Child(parent, name, new float2(0f, 0f), new float2(1f, 0f), float2.Zero, new float2(0f, height));
        var image = slot.AttachComponent<Image>();
        image.Tint.Value = DashTheme.Divider;
        return image;
    }

    public static void SetPaint(RoundedPanel panel, in color fill, in color outline)
        => SetPaint(panel, fill, outline, DashTheme.OutlineWidth);

    public static void SetPaint(RoundedPanel panel, in color fill, in color outline, float ring)
    {
        if (!panel.Color.Value.Equals(fill))
            panel.Color.Value = fill;
        if (!panel.OutlineColor.Value.Equals(outline))
            panel.OutlineColor.Value = outline;
        float thickness = outline.a > 0f ? ring : 0f;
        if (panel.OutlineThickness.Value != thickness)
            panel.OutlineThickness.Value = thickness;
    }

    public static void SetFill(RoundedPanel panel, in color fill)
    {
        if (!panel.Color.Value.Equals(fill))
            panel.Color.Value = fill;
    }

    public static void SetTint(Image image, in color value)
    {
        if (!image.Tint.Value.Equals(value))
            image.Tint.Value = value;
    }

    public static void SetOffsets(RectTransform rect, in float2 offsetMin, in float2 offsetMax)
    {
        if (!rect.OffsetMin.Value.Equals(offsetMin))
            rect.OffsetMin.Value = offsetMin;
        if (!rect.OffsetMax.Value.Equals(offsetMax))
            rect.OffsetMax.Value = offsetMax;
    }

    // from the top left of the row, top counts down
    public static void Place(Slot slot, float x, float top, float width, float height)
    {
        var rect = Rect(slot);
        SetAnchors(rect, new float2(0f, 1f), new float2(0f, 1f));
        SetOffsets(rect, new float2(x, -(top + height)), new float2(x + width, -top));
    }

    public static void SetAnchors(RectTransform rect, in float2 anchorMin, in float2 anchorMax)
    {
        if (!rect.AnchorMin.Value.Equals(anchorMin))
            rect.AnchorMin.Value = anchorMin;
        if (!rect.AnchorMax.Value.Equals(anchorMax))
            rect.AnchorMax.Value = anchorMax;
    }
}

internal sealed class SettingsChip
{
    public readonly Slot Slot;
    public readonly RoundedPanel Panel;
    public readonly Text Text;
    public readonly Button Button;

    private color _fill = DashTheme.Surface;
    private color _hoverFill = DashTheme.SurfaceHover;
    private color _outline = DashTheme.Outline;
    private float _ring = DashTheme.OutlineWidth;
    private bool _hovered;

    private SettingsChip(Slot slot, RoundedPanel panel, Text text, Button button)
    {
        Slot = slot;
        Panel = panel;
        Text = text;
        Button = button;
    }

    public static SettingsChip Build(Slot host, IAssetProvider<FontSet>? font, float fontSize, float radius)
    {
        // Panel before Button, Button.OnAttach adopts an Image on its slot into a color driver and a driven tint
        // cant be written from Bind. RoundedPanel isnt an Image so the paint stays ours -xlinka
        var panel = SettingsUI.Panel(host, DashTheme.Surface, DashTheme.Outline, radius);
        var button = host.AttachComponent<Button>();
        // shrink to fit, a binding cell can hold "D-Pad Up, D-Pad Down"
        var text = SettingsUI.FillLabel(host, "Text", font, fontSize, DashTheme.Text,
            TextHorizontalAlignment.Center, shrinkToFit: true);
        var chip = new SettingsChip(host, panel, text, button);
        button.HoverEntered += _ => chip.SetHovered(true);
        button.HoverExited += _ => chip.SetHovered(false);
        return chip;
    }

    public void SetPaint(in color fill, in color hoverFill, in color outline, in color textColor,
        float ring = DashTheme.OutlineWidth)
    {
        _fill = fill;
        _hoverFill = hoverFill;
        _outline = outline;
        _ring = ring;
        ListingStyle.SetTextColor(Text, textColor);
        Repaint();
    }

    public void SetHovered(bool value)
    {
        if (_hovered == value)
            return;
        _hovered = value;
        Repaint();
    }

    public void SetInteractable(bool value)
    {
        ListingStyle.SetInteractable(Button, value);
        if (!value && _hovered)
        {
            _hovered = false;
            Repaint();
        }
    }

    private void Repaint()
        => SettingsUI.SetPaint(Panel, _hovered && Button.Interactable.Value ? _hoverFill : _fill, _outline, _ring);
}
