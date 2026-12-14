// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// glyph and word groups the layout centres, measured from the words' own drawn glyphs
// fixed offsets put every word that wasn't the one they were tuned on off centre - xlinka
internal static class QuickCentre
{
    // children side by side in the middle of the host, both ways
    public static Slot Row(Slot host, string name, float spacing, MainAxisAlignment along = MainAxisAlignment.Center,
        float left = 0f, float right = 0f)
    {
        var slot = SettingsUI.Fill(host, name, left, 0f, right, 0f);
        var row = slot.AttachComponent<HorizontalLayout>();
        row.Spacing.Value = spacing;
        row.StretchWidth.Value = false;
        row.StretchHeight.Value = false;
        row.MainAlignment.Value = along;
        row.CrossAlignment.Value = LayoutAlignment.Center;
        return slot;
    }

    // children stacked in the middle of the host, each as wide as it
    public static Slot Column(Slot host, string name, float spacing, float left = 0f, float right = 0f,
        MainAxisAlignment along = MainAxisAlignment.Center)
    {
        var slot = SettingsUI.Fill(host, name, left, 0f, right, 0f);
        Stack(slot, spacing, along);
        return slot;
    }

    // a stack inside a row, as wide as its widest word
    public static Slot Lines(Slot row, string name, float spacing)
    {
        var slot = row.AddSlot(name);
        slot.AttachComponent<RectTransform>();
        Stack(slot, spacing);
        return slot;
    }

    public static Slot Strip(Slot column, string name, float spacing, MainAxisAlignment along = MainAxisAlignment.Start)
    {
        var slot = column.AddSlot(name);
        slot.AttachComponent<RectTransform>();
        var row = slot.AttachComponent<HorizontalLayout>();
        row.Spacing.Value = spacing;
        row.StretchWidth.Value = false;
        row.StretchHeight.Value = false;
        row.MainAlignment.Value = along;
        row.CrossAlignment.Value = LayoutAlignment.Center;
        return slot;
    }

    private static void Stack(Slot slot, float spacing, MainAxisAlignment along = MainAxisAlignment.Center)
    {
        var column = slot.AttachComponent<VerticalLayout>();
        column.Spacing.Value = spacing;
        column.StretchWidth.Value = true;
        column.StretchHeight.Value = false;
        column.MainAlignment.Value = along;
    }

    public static Slot Box(Slot layout, string name, float width, float height)
    {
        var slot = layout.AddSlot(name);
        slot.AttachComponent<RectTransform>();
        var size = slot.AttachComponent<LayoutElement>();
        size.MinWidth.Value = width;
        size.PreferredWidth.Value = width;
        size.FlexibleWidth.Value = 0f;
        size.MinHeight.Value = height;
        size.PreferredHeight.Value = height;
        size.FlexibleHeight.Value = 0f;
        return slot;
    }

    public static Image Glyph(Slot layout, Dashboard dash, string name, string icon, float size, in color tint)
    {
        var box = Box(layout, name, size, size);
        var image = box.AttachComponent<Image>();
        image.Texture.Target = dash.IconProvider(icon);
        image.PreserveAspect.Value = true;
        image.HitTarget.Value = false;
        image.Tint.Value = tint;
        return image;
    }

    // one line sized by its own text, measured by its line box so siblings in the same font share one baseline
    // whatever letters they hold. centred on its own drawn letters a word sits a pixel or two off its neighbours
    public static Text Word(Slot layout, string name, IAssetProvider<FontSet>? font, float size, in color tint,
        TextHorizontalAlignment align = TextHorizontalAlignment.Center)
    {
        var slot = layout.AddSlot(name);
        slot.AttachComponent<RectTransform>();
        var text = slot.AttachComponent<Text>();
        text.Font.Target = font!;
        text.Size.Value = size;
        text.Color.Value = tint;
        text.HorizontalAlignment.Value = align;
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        text.WordWrap.Value = false;
        text.Ellipsis.Value = true;
        text.HitTarget.Value = false;
        return text;
    }

    // only where the layout sets the width, a shrinking word tells a row it needs none
    public static Text Shrink(Text text)
    {
        text.AutoSizeHorizontal.Value = true;
        text.AutoSizeFloor.Value = SettingsMetrics.LabelMinSize;
        return text;
    }

    // a lone label with no siblings to line up with, centred on what it draws
    public static Text Ink(Text text)
    {
        text.BlockMeasure.Value = TextBlockMeasure.Glyphs;
        return text;
    }
}
