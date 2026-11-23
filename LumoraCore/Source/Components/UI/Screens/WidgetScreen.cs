// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

public abstract class WidgetScreen : DashboardScreen
{
    protected const float CornerRadius = DashTheme.RadiusCard;

    protected static readonly color RowFill = DashTheme.Surface;
    protected static readonly color RowBorder = DashTheme.Outline;
    protected static readonly color AccentColor = DashTheme.Accent;
    protected static readonly color ControlFill = DashTheme.Field;
    protected static readonly color TabFill = DashTheme.Surface;
    protected static readonly color TextPrimary = DashTheme.Text;
    protected static readonly color TextDim = DashTheme.TextDim;
    // TextDim not TextMuted, used at heading size for real headings and muted at 17 reads as disabled.
    // AddSectionLabel
    // is the small muted one -xlinka
    protected static readonly color SectionTitleColor = DashTheme.TextDim;

    protected Dashboard? _dashboard;

    protected virtual float RowHeight => DashTheme.ControlHeight;

    // null until the dash resolves, and Text with a null font renders nothing, so always go through the dash
    protected IAssetProvider<FontSet>? BodyFont => _dashboard?.Font.Target;
    protected IAssetProvider<FontSet>? SemiboldFont => _dashboard?.FontSemibold.Target ?? _dashboard?.Font.Target;
    protected IAssetProvider<FontSet>? BoldFont => _dashboard?.FontBold.Target ?? _dashboard?.Font.Target;

    protected Dashboard? ResolveDashboard() => _dashboard = Dashboard.Of(Slot);

    protected void MarkDirty() => Slot.GetComponentInParents<Canvas>()?.MarkDirty();

    protected Slot BeginRow(Slot page, string name)
    {
        var row = page.AddSlot(name);
        row.AttachComponent<RectTransform>();
        row.AttachComponent<GraphicChunkRoot>();
        SetFixedHeight(row, RowHeight);
        ApplyRoundedPanel(row, RowFill, RowBorder);
        var h = row.AttachComponent<HorizontalLayout>();
        h.Spacing.Value = 12f;
        h.PaddingLeft.Value = 12f;
        h.PaddingRight.Value = 12f;
        h.ForceExpandWidth.Value = false;
        h.ForceExpandHeight.Value = true;
        return row;
    }

    protected UIBuilder RowBuilder(Slot row)
    {
        var b = new UIBuilder(row);
        b.Font(_dashboard?.Font.Target)
            .TextColor(TextPrimary)
            .ForegroundColor(AccentColor)
            .BackgroundColor(ControlFill)
            .RoundedSprite(_dashboard?.RoundedSprite);
        return b;
    }

    protected static Text AddRowLabel(UIBuilder builder, string content, float size, color textColor, TextHorizontalAlignment alignment)
    {
        var text = builder.Text(content, size, textColor);
        text.HorizontalAlignment.Value = alignment;
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        text.Ellipsis.Value = true;
        return text;
    }

    protected Text AddFillLabel(Slot parent, string content, float size, color textColor)
        => AddFillLabel(parent, content, size, textColor, null);

    protected Text AddFillLabel(Slot parent, string content, float size, color textColor, IAssetProvider<FontSet>? font)
    {
        var labelSlot = parent.AddSlot("Label");
        var labelRect = labelSlot.AttachComponent<RectTransform>();
        labelRect.AnchorMin.Value = float2.Zero;
        labelRect.AnchorMax.Value = float2.One;
        labelRect.OffsetMin.Value = float2.Zero;
        labelRect.OffsetMax.Value = float2.Zero;
        var text = labelSlot.AttachComponent<Text>();
        text.Content.Value = content;
        text.Font.Target = font ?? _dashboard?.Font.Target!;
        text.Size.Value = size;
        text.Color.Value = textColor;
        text.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        text.Ellipsis.Value = true;
        return text;
    }

    // not a row, no fill or outline, sits in the column flow above what it labels
    protected Text AddSectionLabel(Slot parent, string title)
    {
        var row = parent.AddSlot(title + "SectionLabel");
        row.AttachComponent<RectTransform>();
        SetFixedHeight(row, 22f);
        var text = AddFillLabel(row, title.ToUpperInvariant(), DashTheme.FontLabel, DashTheme.TextMuted, SemiboldFont);
        text.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        return text;
    }

    protected BorderedImage ApplyRoundedPanel(Slot slot, color fill, color border)
    {
        var image = slot.AttachComponent<BorderedImage>();
        image.Tint.Value = fill;
        image.BorderTint.Value = border;
        // hairline, a thicker border turns nested boxes into double outlines
        image.BorderThickness.Value = DashTheme.OutlineWidth;
        var rounded = _dashboard?.RoundedSprite;
        if (rounded != null)
        {
            image.Texture.Target = rounded;
            image.NineSlice.Value = true;
            image.Borders.Value = new float4(CornerRadius, CornerRadius, CornerRadius, CornerRadius);
        }
        return image;
    }

    protected BorderedImage ApplyCard(Slot slot, color fill, color outline, float radius)
    {
        var image = slot.GetComponent<BorderedImage>() ?? slot.AttachComponent<BorderedImage>();
        bool hasOutline = outline.a > 0.001f;
        image.Tint.Value = fill;
        image.BorderTint.Value = hasOutline ? outline : new color(0f, 0f, 0f, 0f);
        image.BorderThickness.Value = hasOutline ? DashTheme.OutlineWidth : 0f;
        var rounded = _dashboard?.RoundedSpriteFor(radius);
        if (rounded != null)
        {
            image.Texture.Target = rounded;
            image.NineSlice.Value = true;
            image.Borders.Value = new float4(radius, radius, radius, radius);
        }
        return image;
    }

    // AddColorDriver's derived ramp lands any old where on near-black fills so all four get written
    // disabled = normal, content builds on an inactive slot so the first Apply paints disabled until hover, ffs -xlinka
    protected static ColorDriver DriveCardStates(Button button, BorderedImage panel,
        color normal, color hover, color pressed)
    {
        var driver = button.AddColorDriver(panel.Tint, normal, InteractionColorMode.Direct);
        driver.NormalColor.Value = normal;
        driver.HighlightColor.Value = hover;
        driver.PressedColor.Value = pressed;
        driver.DisabledColor.Value = normal;
        driver.Apply();
        return driver;
    }

    // narrow windows squeeze it toward 70% and the label shrinks with it, the row never pushes out of its window
    protected Slot AddInlineButton(Slot row, string label, color fill, float width, Action onClick)
    {
        var cell = row.AddSlot(label);
        cell.AttachComponent<RectTransform>();
        var element = cell.AttachComponent<LayoutElement>();
        element.MinWidth.Value = MathF.Round(width * 0.7f);
        element.PreferredWidth.Value = width;
        element.FlexibleWidth.Value = 0f;
        element.FlexibleHeight.Value = 1f;
        ApplyRoundedPanel(cell, fill, RowBorder);
        var button = cell.AttachComponent<Button>();
        button.Clicked += (_, _) => onClick();
        var text = AddFillLabel(cell, label, DashTheme.FontBody, OnFill(fill), SemiboldFont);
        text.AutoSizeHorizontal.Value = true;
        text.AutoSizeMin.Value = 11f;
        return cell;
    }

    // DashTheme tokens are already linear, so the luminance sum takes them as is. 0.35 linear ~ 0.63 sRGB -xlinka
    public static color OnFill(in color fill)
        => 0.2126f * fill.r + 0.7152f * fill.g + 0.0722f * fill.b > 0.35f ? DashTheme.TextOnLight : DashTheme.Text;

    protected static void SetFixedHeight(Slot slot, float height)
    {
        var element = slot.GetComponent<LayoutElement>() ?? slot.AttachComponent<LayoutElement>();
        element.MinHeight.Value = height;
        element.PreferredHeight.Value = height;
        element.FlexibleHeight.Value = 0f;
    }
}
