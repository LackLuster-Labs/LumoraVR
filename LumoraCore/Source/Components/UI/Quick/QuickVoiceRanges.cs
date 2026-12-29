// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Audio;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// mute isnt one of them, the mic button beside this already does that - xlinka
internal sealed class QuickVoiceRanges
{
    public const float RowHeight = 34f;
    public const float Gap = 6f;
    public const float Height = RowHeight * 2f + Gap;

    private static readonly (VoiceMode Mode, string Icon, color Hue, LocaleText Word)[] Ranges =
    {
        (VoiceMode.Whisper, DashTheme.VoiceWhisperIcon, DashTheme.VoiceWhisper, "Dash.Voice.Whisper".AsLocale("Whisper")),
        (VoiceMode.Normal, DashTheme.VoiceNormalIcon, DashTheme.VoiceNormal, "Dash.Voice.Normal".AsLocale("Normal")),
        (VoiceMode.Shout, DashTheme.VoiceShoutIcon, DashTheme.VoiceShout, "Dash.Voice.Shout".AsLocale("Shout")),
        (VoiceMode.Broadcast, DashTheme.VoiceBroadcastIcon, DashTheme.VoiceBroadcast, "Dash.Voice.Broadcast".AsLocale("Broadcast")),
    };

    private sealed class Cell
    {
        public RoundedPanel Plate = null!;
        public RoundedButton Button = null!;
        public Image Glyph = null!;
        public Text Word = null!;
        public bool Hovered;
    }

    private readonly Cell[] _cells = new Cell[Ranges.Length];
    private readonly System.Func<World?> _world;

    public Button ButtonOf(VoiceMode mode) => _cells[System.Array.FindIndex(Ranges, range => range.Mode == mode)].Button;

    public QuickVoiceRanges(Dashboard dash, Slot host, float leastText, System.Func<World?> world)
    {
        _world = world;
        for (int i = 0; i < Ranges.Length; i++)
        {
            var range = Ranges[i];
            int column = i % 2;
            float top = (i / 2) * (RowHeight + Gap);
            var slot = SettingsUI.Child(host, range.Icon, new float2(column * 0.5f, 1f), new float2((column + 1) * 0.5f, 1f),
                new float2(column * Gap * 0.5f, -(top + RowHeight)), new float2((column - 1) * Gap * 0.5f, -top));
            var cell = new Cell { Plate = SettingsUI.Panel(slot, BigPaint.Card, BigPaint.CardRim, DashTheme.RadiusControl) };
            cell.Glyph = SettingsUI.Child(slot, "Glyph", new float2(0f, 0.5f), new float2(0f, 0.5f), new float2(11f, -9f), new float2(29f, 9f))
                .AttachComponent<Image>();
            cell.Glyph.Texture.Target = dash.IconProvider(range.Icon);
            cell.Glyph.PreserveAspect.Value = true;
            cell.Glyph.HitTarget.Value = false;
            cell.Word = SettingsUI.Label(slot, "Word", dash.FontSemibold.Target ?? dash.Font.Target, DashTheme.FontSmall, DashTheme.Text,
                TextHorizontalAlignment.Left, float2.Zero, float2.One, new float2(37f, 0f), new float2(-8f, 0f), shrinkToFit: true);
            cell.Word.AutoSizeFloor.Value = leastText;
            cell.Word.HitTarget.Value = false;
            LocaleTextRegistry.Bind(cell.Word, range.Word);
            cell.Button = slot.AttachComponent<RoundedButton>();
            cell.Button.CornerRadius.Value = DashTheme.RadiusControl;
            cell.Button.Clicked += (_, _) => Pick(range.Mode);
            cell.Button.HoverEntered += _ => { cell.Hovered = true; Show(); };
            cell.Button.HoverExited += _ => { cell.Hovered = false; Show(); };
            _cells[i] = cell;
        }
        Show();
    }

    // picking one also unmutes
    private void Pick(VoiceMode mode)
    {
        var user = _world()?.LocalUser;
        if (user == null || user.IsDestroyed)
            return;
        EngineSettings.MicrophoneMuted = false;
        user.VoiceMode = mode;
        Show();
    }

    public void Show()
    {
        var user = _world()?.LocalUser;
        bool there = user != null && !user.IsDestroyed;
        for (int i = 0; i < Ranges.Length; i++)
        {
            var cell = _cells[i];
            if (cell == null || cell.Button.IsDestroyed)
                continue;
            var hue = Ranges[i].Hue;
            bool allowed = there && Ranges[i].Mode <= user!.MaxAllowedVoiceMode;
            bool picked = there && !EngineSettings.MicrophoneMuted && user!.ActiveVoiceMode == Ranges[i].Mode;
            SettingsUI.SetPaint(cell.Plate, picked ? BigPaint.On(hue, cell.Hovered) : allowed && cell.Hovered ? BigPaint.CardHover : BigPaint.Card,
                picked ? BigPaint.OnRim(hue) : BigPaint.CardRim);
            SettingsUI.SetTint(cell.Glyph, allowed ? hue : DashTheme.TextMuted);
            ListingStyle.SetTextColor(cell.Word, allowed ? DashTheme.Text : DashTheme.TextMuted);
            ListingStyle.SetInteractable(cell.Button, allowed);
        }
    }
}
