// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class SettingsFinder
{
    public const float Height = 34f;
    private const float Glass = 14f;
    private const float Cross = 24f;
    private const int Longest = 64;

    private static readonly LocaleText Prompt = "Settings.Find".AsLocale("Find a setting");

    public readonly Slot Slot;
    public readonly TextInput Input;
    private readonly Slot _clear;
    private readonly Action<string> _typed;
    private string _last = string.Empty;

    public Slot ClearSlot => _clear;

    public SettingsFinder(Slot host, SettingsFonts fonts, Func<string, IAssetProvider<TextureAsset>?> icons, Action<string> typed, Action entered)
    {
        Slot = host;
        _typed = typed;
        host.AttachComponent<DrawBatchRoot>();
        Input = DashTextField.Attach(host, fonts.Body, SettingsMetrics.LabelSize, Prompt.Resolve(), Longest, BigPaint.CardRim);
        host.GetComponent<RoundedPanel>()!.CornerRadius.Value = SettingsMetrics.ControlRadius;
        LocaleTextRegistry.Bind(Input.Placeholder, Prompt);
        if (host.FindChild("Text", recursive: false) is { } text)
            SettingsUI.SetOffsets(SettingsUI.Rect(text), new float2(11f + Glass + 9f, 0f), new float2(-(Cross + 7f), 0f));
        var left = new float2(0f, 0.5f);
        var glass = SettingsUI.Child(host, "Glass", left, left, new float2(11f, -Glass * 0.5f), new float2(11f + Glass, Glass * 0.5f)).AttachComponent<Image>();
        glass.Texture.Target = icons("inspect")!;
        glass.PreserveAspect.Value = true;
        glass.HitTarget.Value = false;
        glass.Tint.Value = DashTheme.TextMuted;

        var right = new float2(1f, 0.5f);
        _clear = SettingsUI.Child(host, "Clear", right, right, new float2(-(Cross + 5f), -Cross * 0.5f), new float2(-5f, Cross * 0.5f));
        var plate = SettingsUI.Panel(_clear, color.Transparent, color.Transparent, DashTheme.RadiusChip);
        var middle = new float2(0.5f, 0.5f);
        var glyph = SettingsUI.Child(_clear, "Glyph", middle, middle, new float2(-5f, -5f), new float2(5f, 5f)).AttachComponent<Image>();
        glyph.Texture.Target = icons("close")!;
        glyph.PreserveAspect.Value = true;
        glyph.HitTarget.Value = false;
        glyph.Tint.Value = DashTheme.TextDim;
        var button = _clear.AttachComponent<RoundedButton>();
        button.CornerRadius.Value = DashTheme.RadiusChip;
        button.HoverEntered += _ => SettingsUI.SetFill(plate, DashTheme.SurfaceHover);
        button.HoverExited += _ => SettingsUI.SetFill(plate, color.Transparent);
        button.Clicked += (_, _) => Clear();
        _clear.ActiveSelf.Value = false;

        Input.EditingChanged += (_, value) => Typed(value);
        // escape puts back what was there before, so it is read once more on the way out
        Input.FocusLost += (_, _) => Typed(Input.Text.Value ?? string.Empty);
        Input.Text.OnChanged += _ => Typed(Input.Text.Value ?? string.Empty);
        Input.EditingFinished += (_, value) =>
        {
            Typed(value);
            if (value.Trim().Length > 0)
                entered();
        };
    }

    private void Typed(string value)
    {
        value ??= string.Empty;
        if (value == _last)
            return;
        _last = value;
        ListingStyle.SetActive(_clear, value.Length > 0);
        _typed(value);
    }

    public void Clear()
    {
        if (Input.IsFocused)
            Input.Unfocus();
        Input.Text.Value = string.Empty;
        Typed(string.Empty);
    }
}
