// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class SettingsOpenerTemplate : SettingsRowTemplate
{
    private const float Arrow = 13f;
    private const float ArrowGap = 13f;
    private const float NowSize = 13f;
    private const float NowMost = 200f;

    private readonly Action<SettingsOpener> _toggle;
    private readonly Func<string, IAssetProvider<TextureAsset>?> _icons;

    public SettingsOpenerTemplate(SettingsFonts fonts, Action<SettingsOpener> toggle, Func<string, IAssetProvider<TextureAsset>?> icons) : base(fonts)
    {
        _toggle = toggle;
        _icons = icons;
    }

    // no line under an open one, its inner rows carry on below
    public override bool RuleBelow(ListingItem item) => item is not SettingsOpener { Open: true };

    protected override float ControlHeight(ListingItem item) => ToggleSwitch.TrackHeight;

    private static string NowOf(ListingItem item)
        => item is SettingsOpener { Read: null, Open: false, Now: { } now } ? now() : string.Empty;

    protected override float Own(ListingItem item)
    {
        if (item is SettingsOpener { Read: not null })
            return Arrow + ArrowGap + ToggleSwitch.TrackWidth;
        float words = NowOf(item) is { Length: > 0 } now ? MathF.Min(NowMost, Room.MeasureWidth(Fonts.Medium, now, NowSize) + 2f) + ArrowGap : 0f;
        return Arrow + words;
    }

    public override ListingRow Build(ListingView view, UIBuilder builder, Slot row)
    {
        var shell = BuildShell(row, clickable: true);
        var right = new float2(1f, 0.5f);
        var glyph = SettingsUI.Child(shell.Control, "Arrow", right, right, new float2(-Arrow, -Arrow * 0.5f), new float2(0f, Arrow * 0.5f)).AttachComponent<Image>();
        glyph.PreserveAspect.Value = true;
        glyph.HitTarget.Value = false;
        glyph.Tint.Value = DashTheme.TextDim;
        var now = SettingsUI.Label(shell.Control, "Now", Fonts.Medium, NowSize, BigPaint.RowWord, TextHorizontalAlignment.Right,
            float2.Zero, float2.One, float2.Zero, new float2(-(Arrow + ArrowGap), 0f), shrinkToFit: true);
        now.HitTarget.Value = false;
        var made = new OpenerRow { Template = this, Shell = shell, Glyph = glyph, Now = now };
        glyph.Texture.Target = _icons("chevron-down")!;
        shell.Click!.Clicked += (_, _) =>
        {
            if (made.Item is SettingsOpener opener)
                _toggle(opener);
        };
        return made;
    }

    private sealed class OpenerRow : ListingRow
    {
        // a press this far beside the switch is still meant for it
        private const float Around = 8f;

        public required SettingsOpenerTemplate Template;
        public required SettingsRowShell Shell;
        public required Image Glyph;
        public required Text Now;

        private Slot? _switchHost;
        private ToggleSwitch? _switch;

        private void AddSwitch()
        {
            const float left = Arrow + ArrowGap;
            _switchHost = SettingsUI.Child(Shell.Control, "Switch", new float2(1f, 0f), float2.One,
                new float2(-(left + ToggleSwitch.TrackWidth + Around), 0f), new float2(-(left - Around), 0f));
            var press = _switchHost.AttachComponent<Button>();
            press.Clicked += (_, _) =>
            {
                if (Item is not SettingsOpener { Interactable: true, Read: { } read, Write: { } write } opener)
                    return;
                write(!read());
                Bind(opener);
            };
            var place = SettingsUI.Fill(_switchHost, "Place", Around, 0f, Around, 0f);
            _switch = ToggleSwitch.Build(place, null, worded: false);
        }

        public override void Bind(ListingItem item)
        {
            Shell.Own = Template.Own(item);
            Shell.Bind(item, useDetailAsHint: true);
            if (item is not SettingsOpener opener)
                return;
            ListingStyle.SetText(Now, NowOf(item));
            ListingStyle.SetTextColor(Now, opener.NowInk?.Invoke() ?? BigPaint.RowWord);
            if (opener.Read != null && _switch == null)
                AddSwitch();
            if (_switchHost != null)
                ListingStyle.SetActive(_switchHost, opener.Read != null);
            if (opener.Read != null)
                _switch!.SetValue(opener.Read(), opener.Interactable);
            if (Glyph.FlipVertical.Value != opener.Open)
                Glyph.FlipVertical.Value = opener.Open;
            SettingsUI.SetTint(Glyph, opener.Open ? DashTheme.Text : DashTheme.TextDim);
        }

        public override void Unbind() => Shell.Unbind();
    }
}
