// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

// the inspector's look for the windows around it: wizards, pickers, browsers. the shared builders stay as they are,
// these restyle what they make so a caller that hangs things off the result keeps working
internal static class WindowLook
{
    public const float SectionSize = InspectorUI.FontSize - 2f;
    public const float ButtonSize = InspectorUI.FontSize - 1f;

    // returns the header row, its label still takes the flexible width so a button appended to it lands hard right
    public static Slot Section(Slot parent, in LocaleText label, Slot theme)
    {
        var row = InspectorUI.SectionHeader(parent, in label, theme);
        Quiet(parent, row);
        return row;
    }

    public static Slot Section(Slot parent, string label, Slot theme)
    {
        var row = InspectorUI.SectionHeader(parent, label, theme);
        Quiet(parent, row);
        return row;
    }

    private static void Quiet(Slot parent, Slot row)
    {
        if (row.GetComponentInChildren<Text>() is { } words)
        {
            words.Color.Value = InspectorLook.Dim;
            words.Size.Value = SectionSize;
            InspectorLook.Embolden(words, row);
        }
        // the shared header adds its rule straight after the row
        var children = parent.Children;
        if (children.Count == 0 || children[children.Count - 1] is not { } rule || rule.Name.Value != "Divider")
            return;
        if (rule.GetComponent<Image>() is { } line)
            line.Tint.Value = InspectorLook.Line;
        if (rule.GetComponent<LayoutElement>() is { } element)
        {
            element.MinHeight.Value = 1f;
            element.PreferredHeight.Value = 1f;
        }
    }

    public static Text Caption(Text text)
    {
        text.Color.Value = InspectorLook.Dim;
        InspectorLook.Embolden(text, text.Slot);
        return text;
    }

    // writes only what differs, a refresh with nothing new costs nothing
    public static void Paint(Button? button, InspectorLook.Tone tone)
    {
        var (fill, rim, ink) = InspectorLook.Colours(tone);
        (color hover, color pressed) = tone switch
        {
            InspectorLook.Tone.Quiet => (InspectorLook.Hover, InspectorLook.Pressed),
            InspectorLook.Tone.Accent => (DashTheme.AccentHover, DashTheme.AccentPressed),
            InspectorLook.Tone.Danger => (InspectorLook.DangerHover, InspectorLook.DangerPressed),
            _ => (DashTheme.SurfaceHover, DashTheme.SurfacePressed),
        };
        Paint(button, fill, rim, ink, hover, pressed, tone == InspectorLook.Tone.Plain ? InspectorLook.Dim : ink);
    }

    public static void Picked(Button? button, bool picked, in color ink)
    {
        if (picked)
            Paint(button, InspectorLook.Selected, DashTheme.Accent, ink, InspectorLook.Selected, DashTheme.SurfacePressed, ink);
        else
            Paint(button, InspectorUI.RowColor, color.Transparent, ink, DashTheme.SurfaceHover, DashTheme.SurfacePressed, ink);
    }

    public static void Paint(Button? button, in color fill, in color rim, in color ink, in color hover, in color pressed, in color mark)
    {
        if (button == null || button.IsDestroyed || button.Slot.GetComponent<LookPlate>() is not { } plate)
            return;
        if (plate.Rim.Value != rim)
            plate.Rim.Value = rim;
        bool driven = false;
        foreach (var driver in button.Slot.GetComponents<StateTint>())
        {
            if (!ReferenceEquals(driver.Target.Target, plate.Tint))
                continue;
            driven = true;
            if (driver.RestColor.Value != fill || driver.HoverColor.Value != hover || driver.PushedColor.Value != pressed)
                InspectorLook.Shades(driver, fill, hover, pressed);
        }
        if (!driven && plate.Tint.Value != fill)
            plate.Tint.Value = fill;
        if (Words(button) is { } words && words.Color.Value != ink)
            words.Color.Value = ink;
        var icon = button.Slot.FindChild("Icon", recursive: false);
        if (icon != null && InspectorLook.TintOf(icon.GetComponent<Graphic>()) is { } tint && tint.Value != mark)
            tint.Value = mark;
    }

    // the plates keep their rest colour when switched off, so a button that can be switched off goes dark instead or
    // it still looks pressable - xlinka
    public static Button Dimmable(Button button)
    {
        if (button.Slot.GetComponent<LookPlate>() is not { } plate)
            return button;
        foreach (var driver in button.Slot.GetComponents<StateTint>())
        {
            if (ReferenceEquals(driver.Target.Target, plate.Tint))
                driver.DisabledColor.Value = InspectorUI.RowColor;
        }
        return button;
    }

    // through the relay, not the stepper's own closure, so anyone the window is shared with can press it
    public static Button Side(UIBuilder ui, Component handler, string argument, string icon, float width = 32f)
    {
        var button = InspectorLook.IconButton(ui, handler, argument, icon, width, InspectorLook.Dim, 13f, backed: true);
        Paint(button, InspectorLook.Card, color.Transparent, InspectorLook.Dim, DashTheme.SurfaceHover, DashTheme.SurfacePressed, InspectorLook.Dim);
        return button;
    }

    public static Text? Words(Button button) => button.Slot.FindChild("Text", recursive: false)?.GetComponent<Text>();

    public static Button Inked(Button button, in color ink)
    {
        if (Words(button) is { } words)
            words.Color.Value = ink;
        return button;
    }

    // the press is a closure so only the machine that built it can press it, only for windows each machine builds for
    // itself. a width below zero keeps the width the caller pushed
    public static Button Pressable(UIBuilder ui, Action<Button, UIInteractionContext> press, in LocaleText label, float width,
        string? icon, InspectorLook.Tone tone = InspectorLook.Tone.Plain, float size = ButtonSize)
    {
        ui.PushStyle();
        if (width > 0f)
            ui.MinWidth(width).PreferredWidth(width).FlexibleWidth(0f);
        else if (width == 0f)
            ui.FlexibleWidth(1f);
        var slot = ui.Next("Button");
        ui.PopStyle();
        var (fill, rim, ink) = InspectorLook.Colours(tone);
        var plate = slot.AttachComponent<LookPlate>();
        plate.CornerRadius.Value = InspectorLook.Radius;
        plate.Tint.Value = fill;
        plate.Rim.Value = rim;
        var button = slot.AttachComponent<Button>();
        button.AddStateTint(plate.Tint, fill);
        button.SetAction(press);
        float left = InspectorLook.Pad;
        if (icon != null)
        {
            InspectorLook.IconAt(slot, icon, InspectorLook.Pad, InspectorLook.IconSize, tone == InspectorLook.Tone.Plain ? InspectorLook.Dim : ink);
            left = InspectorLook.Pad + InspectorLook.IconSize + InspectorLook.IconGap;
        }
        var textSlot = slot.AddSlot("Text");
        var rect = textSlot.AttachComponent<RectTransform>();
        InspectorUI.FillParent(rect);
        rect.OffsetMin.Value = new float2(left, 0f);
        rect.OffsetMax.Value = new float2(-4f, 0f);
        var words = textSlot.AttachComponent<Text>();
        words.Size.Value = size;
        words.Color.Value = ink;
        words.Font.Target = ui.Style.Font!;
        words.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        words.HorizontalAlignment.Value = icon == null ? TextHorizontalAlignment.Center : TextHorizontalAlignment.Left;
        words.WordWrap.Value = false;
        LocaleTextRegistry.Bind(words, in label);
        Paint(button, tone);
        return button;
    }

    // the row itself is the button with its icon and words laid out by the row's own layout, one slot fewer than a
    // button inside a row so a long list costs no more than it did with plain text buttons
    public static Button RowButton(Slot row, UIBuilder ui, Component handler, string argument, in LocaleText label, string? icon,
        InspectorLook.Tone tone, float size)
    {
        var button = RowPlate(row, ui, in label, icon, tone, size);
        var relay = row.AttachComponent<InspectorButtonRelay>();
        relay.Argument.Value = argument;
        relay.Handler.Target = handler;
        button.SetAction(relay.OnPressed);
        return button;
    }

    public static Button RowButton(Slot row, UIBuilder ui, Action<Button, UIInteractionContext> press, in LocaleText label, string? icon,
        InspectorLook.Tone tone, float size)
    {
        var button = RowPlate(row, ui, in label, icon, tone, size);
        button.SetAction(press);
        return button;
    }

    private static Button RowPlate(Slot row, UIBuilder ui, in LocaleText label, string? icon, InspectorLook.Tone tone, float size)
    {
        var (fill, rim, ink) = InspectorLook.Colours(tone);
        var plate = row.AttachComponent<LookPlate>();
        plate.CornerRadius.Value = InspectorLook.Radius;
        plate.Tint.Value = fill;
        plate.Rim.Value = rim;
        var button = row.AttachComponent<Button>();
        button.AddStateTint(plate.Tint, fill);
        if (row.GetComponent<HorizontalLayout>() is { } layout)
        {
            layout.PaddingLeft.Value = InspectorLook.Pad;
            layout.Spacing.Value = InspectorLook.IconGap;
        }
        if (icon != null)
        {
            ui.PushStyle().MinWidth(InspectorLook.IconSize).PreferredWidth(InspectorLook.IconSize).FlexibleWidth(0f);
            var mark = ui.Next("Icon");
            ui.PopStyle();
            InspectorLook.Mark(mark, icon, InspectorLook.IconSize, tone == InspectorLook.Tone.Plain ? InspectorLook.Dim : ink);
        }
        ui.PushStyle().MinWidth(0f).FlexibleWidth(1f);
        var textSlot = ui.Next("Text");
        ui.PopStyle();
        var words = textSlot.AttachComponent<Text>();
        words.Size.Value = size;
        words.Color.Value = ink;
        words.Font.Target = ui.Style.Font!;
        words.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        words.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        words.WordWrap.Value = false;
        words.ClipToRect.Value = true;
        LocaleTextRegistry.Bind(words, in label);
        Paint(button, tone);
        return button;
    }

    public static Button Snug(Button button)
    {
        if (Words(button)?.RectTransform is { } rect)
        {
            rect.OffsetMin.Value = new float2(4f, 0f);
            rect.OffsetMax.Value = new float2(-4f, 0f);
        }
        return button;
    }

    public static Button Lefted(Button button, float left = 12f)
    {
        if (Words(button) is { } words)
        {
            words.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
            if (words.RectTransform is { } rect)
                rect.OffsetMin.Value = new float2(left, 0f);
        }
        return button;
    }
}
