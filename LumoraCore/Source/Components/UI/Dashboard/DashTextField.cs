// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal static class DashTextField
{
    public const float TextInset = 12f;
    public const int WorldNameLength = 64;

    public static TextInput AttachChat(Slot slot, IAssetProvider<FontSet>? font, float fontSize, string placeholder,
        int maxLength)
        => AttachChat(slot, font, fontSize, placeholder, maxLength, _ => DashTheme.Outline);

    public static TextInput AttachChat(Slot slot, IAssetProvider<FontSet>? font, float fontSize, string placeholder,
        int maxLength, Func<TextInput, color> rim)
    {
        var input = Attach(slot, font, fontSize, placeholder, maxLength, rim);
        input.Multiline.Value = true;
        input.SubmitOnEnter.Value = true;
        var text = slot.FindChild("Text", recursive: false)!.GetComponent<Helio.UI.Text>()!;
        text.WordWrap.Value = true;
        text.VerticalAlignment.Value = TextVerticalAlignment.Top;
        SettingsUI.SetOffsets(SettingsUI.Rect(text.Slot), new float2(TextInset, 6f), new float2(-TextInset, -6f));
        return input;
    }

    public static TextInput Attach(Slot slot, IAssetProvider<FontSet>? font, float fontSize, string placeholder,
        int maxLength)
        => Attach(slot, font, fontSize, placeholder, maxLength, DashTheme.Outline);

    // rim is the outline colour at rest
    public static TextInput Attach(Slot slot, IAssetProvider<FontSet>? font, float fontSize, string placeholder,
        int maxLength, color rim)
        => Attach(slot, font, fontSize, placeholder, maxLength, _ => rim);

    // a rim asked again on every repaint, so a field marked as missing goes back to plain once something is typed
    public static TextInput Attach(Slot slot, IAssetProvider<FontSet>? font, float fontSize, string placeholder,
        int maxLength, Func<TextInput, color> rim)
    {
        TextInput input = null!;
        var panel = SettingsUI.Panel(slot, DashTheme.Field, DashTheme.Outline, DashTheme.RadiusControl);
        slot.AttachComponent<Mask>().ShowShape.Value = true;
        input = slot.AttachComponent<TextInput>();
        input.Placeholder.Value = placeholder;
        input.MaxLength.Value = maxLength;

        // TextInput finds its text by child name, "Text" is load-bearing
        var text = SettingsUI.Label(slot, "Text", font, fontSize, DashTheme.Text, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(TextInset, 0f), new float2(-TextInset, 0f));
        text.Ellipsis.Value = false;
        text.KeepCaretVisible.Value = true;
        text.CaretColor.Value = DashTheme.Text;
        text.SelectionColor.Value = DashTheme.Accent.WithAlpha(0.35f);

        void Paint()
        {
            if (panel.IsDestroyed || text.IsDestroyed)
                return;
            bool focused = input.IsFocused;
            SettingsUI.SetPaint(panel, DashTheme.Field, focused ? DashTheme.Accent : rim(input));
            bool hint = !focused && string.IsNullOrEmpty(input.Text.Value);
            ListingStyle.SetTextColor(text, hint ? DashTheme.TextMuted
                : input.ReadOnly.Value ? DashTheme.TextDim : DashTheme.Text);
        }
        input.EditingStarted += _ => Paint();
        input.EditingChanged += (_, _) => Paint();
        input.FocusLost += (_, _) => Paint();
        input.Text.OnChanged += _ => Paint();
        input.ReadOnly.OnChanged += _ => Paint();
        Paint();
        return input;
    }
}
