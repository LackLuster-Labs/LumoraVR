// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Layout;
using Helio.UI.Listing;
using Lumora.Core.Audio;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
public sealed class VoiceWidgetPreset : HomeWidgetPreset
{
    private const float Inset = 4f;
    private const float Gap = 4f;

    private static readonly VoiceMode[] Modes = [
        VoiceMode.Whisper, VoiceMode.Normal, VoiceMode.Shout, VoiceMode.Broadcast
    ];

    // fixed cell per switch, everything left over goes to the meter so it's the widest thing on the strip
    private const float ButtonWidth = 44f;
    private const float MeterMinWidth = 120f;
    // top bar sizes, laser-sized switches and a short meter
    private const float CompactButtonWidth = 28f;
    private const float CompactMeterWidth = 40f;
    private const float CompactGlyph = 16f;

    public static float CompactWidth => 5f * CompactButtonWidth + 5f * Gap + CompactMeterWidth + 2f * Inset;
    public static float FullWidth => 5f * ButtonWidth + 5f * Gap + MeterMinWidth + 2f * Inset;
    public static float ControlsWidth => 5f * ButtonWidth + 4f * Gap + 2f * Inset;
    private const float MeterHeight = 12f;
    private const float MeterPad = 2f;
    private const float PeakWidth = 3f;
    private const float MeterInterval = 0.05f;

    // a rect write re-tessellates the chunk, only move the bar when it's visible
    private const float MeterEpsilon = 0.01f;

    // max fall in full-scale units per second. rise is instant so a syllable lands, an instant fall would just
    // flicker -xlinka
    private const float MeterRelease = 4f;

    // peak marker falls much slower than the bar on purpose, it shows the last loud peak after the bar has dropped -xlinka
    private const float PeakRelease = 0.6f;

    private readonly Button?[] _modeButtons = new Button?[4];
    private Button? _muteButton;
    private AudioInput? _metered;
    private RectTransform? _meterFill;
    private RectTransform? _meterPeak;
    private float _meterTimer;
    private float _meterLevel;
    private float _peakLevel;
    private float _shownLevel = -1f;
    private float _shownPeak = -1f;
    private VoiceMode _lastActive;
    private VoiceMode _lastMax;
    private bool _lastMuted;
    private bool _lastWaiting;
    private bool _stateKnown;

    // set before Build by a host with little room
    public bool Compact { get; set; }

    // set before Build to use one accent across all voice ranges - xlinka
    public bool Quiet { get; set; }

    // the top bar draws the meter, its dropdown only needs the switches
    public bool ShowMeter { get; set; } = true;

    public VoiceWidgetPreset()
    {
        MinSize.Value = new float2(5f * ButtonWidth + 5f * Gap + MeterMinWidth + 2f * Inset, 32f);
        PreferredSize.Value = new float2(480f, 40f);
        MaxSize.Value = new float2(700f, 60f);
    }

    protected override void Build(Widget widget, Slot root)
    {
        var strip = root.AddSlot("Strip");
        var rect = strip.AttachComponent<RectTransform>();
        rect.AnchorMin.Value = float2.Zero;
        rect.AnchorMax.Value = float2.One;
        rect.OffsetMin.Value = new float2(Inset, Inset);
        rect.OffsetMax.Value = new float2(-Inset, -Inset);

        var ui = new UIBuilder(strip);
        ui.Font(SemiboldFont);
        ui.FontSize(DashTheme.FontSmall);
        ui.TextColor(DashTheme.Text);
        ui.HorizontalLayout(Gap);
        FillRect(ui.Current.GetComponent<RectTransform>() ?? ui.Current.AttachComponent<RectTransform>());
        float buttonWidth = Compact ? CompactButtonWidth : ButtonWidth;
        float glyph = Compact ? CompactGlyph : 22f;
        float meterWidth = Compact ? CompactMeterWidth : MeterMinWidth;
        ui.PushStyle().MinWidth(buttonWidth).PreferredWidth(buttonWidth).FlexibleWidth(0f);
        _muteButton = IconButton(ui, DashTheme.VoiceMuteIcon, glyph, ToggleMute);
        for (int i = 0; i < Modes.Length; i++)
        {
            var mode = Modes[i];
            _modeButtons[i] = IconButton(ui, DashTheme.VoiceIcons[i + 1], glyph, () => SetMode(mode));
        }
        ui.PopStyle();

        if (!ShowMeter)
        {
            ui.Ascend();
            _stateKnown = false;
            Poll();
            return;
        }

        ui.PushStyle().MinWidth(meterWidth).PreferredWidth(meterWidth).FlexibleWidth(1f);
        var meter = ui.Empty("Meter");
        ui.PopStyle();
        var track = meter.AddSlot("Track");
        var trackRect = track.AttachComponent<RectTransform>();
        trackRect.AnchorMin.Value = new float2(0f, 0.5f);
        trackRect.AnchorMax.Value = new float2(1f, 0.5f);
        trackRect.OffsetMin.Value = new float2(0f, -MeterHeight * 0.5f);
        trackRect.OffsetMax.Value = new float2(0f, MeterHeight * 0.5f);
        SettingsUI.Panel(track, DashTheme.MeterTrack, DashTheme.Outline, MeterHeight * 0.5f);

        // inner slot, anchor 0..1 and keep the tracks padding. signed offsets invert the rect at zero level, fun -xlinka
        var inner = track.AddSlot("Inner");
        var innerRect = inner.AttachComponent<RectTransform>();
        innerRect.AnchorMin.Value = float2.Zero;
        innerRect.AnchorMax.Value = float2.One;
        innerRect.OffsetMin.Value = new float2(MeterPad, MeterPad);
        innerRect.OffsetMax.Value = new float2(-MeterPad, -MeterPad);

        var fill = inner.AddSlot("Fill");
        _meterFill = fill.AttachComponent<RectTransform>();
        _meterFill.AnchorMin.Value = float2.Zero;
        _meterFill.AnchorMax.Value = new float2(0f, 1f);
        _meterFill.OffsetMin.Value = float2.Zero;
        _meterFill.OffsetMax.Value = float2.Zero;
        SettingsUI.Panel(fill, DashTheme.Positive, color.Transparent, (MeterHeight - 2f * MeterPad) * 0.5f);

        var peak = inner.AddSlot("Peak");
        _meterPeak = peak.AttachComponent<RectTransform>();
        _meterPeak.AnchorMin.Value = float2.Zero;
        _meterPeak.AnchorMax.Value = new float2(0f, 1f);
        _meterPeak.OffsetMin.Value = float2.Zero;
        _meterPeak.OffsetMax.Value = new float2(PeakWidth, 0f);
        SettingsUI.Panel(peak, DashTheme.MeterPeak, color.Transparent, PeakWidth * 0.5f);

        _meterLevel = 0f;
        _peakLevel = 0f;
        _shownLevel = 0f;
        _shownPeak = 0f;
        ui.Ascend();

        // OnUpdate stops while inactive so closing the dash would leave the subscription held and the capture device open -xlinka
        Slot.ActiveChanged += OnSlotActiveChanged;

        _stateKnown = false;
        Poll();
    }

    protected override void Poll()
    {
        var user = World?.LocalUser;
        if (user == null || user.IsDestroyed)
            return;

        bool muted = EngineSettings.MicrophoneMuted;
        // push to talk with the control up, the picked range shows in its colour on an unlit switch till you talk
        bool waiting = !muted && !MicTalk.Sending;
        var active = user.ActiveVoiceMode;
        var max = user.MaxAllowedVoiceMode;
        if (_stateKnown && muted == _lastMuted && waiting == _lastWaiting && active == _lastActive && max == _lastMax)
            return;
        _stateKnown = true;
        _lastMuted = muted;
        _lastWaiting = waiting;
        _lastActive = active;
        _lastMax = max;

        for (int i = 0; i < Modes.Length; i++)
        {
            var button = _modeButtons[i];
            if (button == null || button.IsDestroyed)
                continue;
            bool allowed = Modes[i] <= max;
            bool picked = !muted && active == Modes[i];
            Paint(button, picked && !waiting, allowed, Quiet ? DashTheme.Accent : DashTheme.VoiceColors[i + 1], standby: picked && waiting);
            ListingStyle.SetInteractable(button, allowed && !WidgetPanel.EditMode);
        }

        // mute is the capture switch, not a range. the picked range stays, so unmuting goes back to it
        if (_muteButton != null && !_muteButton.IsDestroyed)
            Paint(_muteButton, muted || active == VoiceMode.Mute, true, Quiet ? DashTheme.Accent : DashTheme.VoiceMute);
    }

    private static Button IconButton(UIBuilder ui, string icon, float size, Action onClick)
    {
        var button = ui.Button(string.Empty, (_, _) => onClick(), DashTheme.GlassCard);
        var glyph = button.Slot.AddSlot("Icon");
        var rect = glyph.AttachComponent<RectTransform>();
        rect.AnchorMin.Value = new float2(0.5f, 0.5f);
        rect.AnchorMax.Value = new float2(0.5f, 0.5f);
        rect.OffsetMin.Value = new float2(-size * 0.5f, -size * 0.5f);
        rect.OffsetMax.Value = new float2(size * 0.5f, size * 0.5f);
        var picture = glyph.AttachComponent<Lumora.Core.Assets.ImageProvider>();
        picture.GenerateMipmaps.Value = false;
        picture.URL.Value = new Uri("res://Assets/Textures/Icons/" + icon + ".svg");
        var image = glyph.AttachComponent<Image>();
        image.Texture.Target = picture;
        image.Tint.Value = color.White;
        return button;
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (IsDestroyed || !ShowMeter)
            return;
        _meterTimer += delta;
        if (_meterTimer < MeterInterval)
            return;
        float step = _meterTimer;
        _meterTimer = 0f;

        bool muted = EngineSettings.MicrophoneMuted;
        // capture runs only while subscribed so the meter holds its own subscription or reads a closed device
        // muted drops it, no open mic just for a meter -xlinka
        SetMetering(Slot.IsActive && !muted);
        if (!Slot.IsActive)
            return;

        float peak = _metered?.LastPeak ?? 0f;
        // sqrt so quiet speech still moves the bar, linear sits at zero until you shout. push to talk let go reads
        // nothing, nothing is sent
        float target = muted || !MicTalk.Sending ? 0f : MathF.Min(1f, MathF.Sqrt(MathF.Max(0f, peak)));
        _meterLevel = target >= _meterLevel ? target : MathF.Max(target, _meterLevel - MeterRelease * step);
        _peakLevel = _meterLevel >= _peakLevel ? _meterLevel : MathF.Max(_meterLevel, _peakLevel - PeakRelease * step);

        PaintMeter(_meterLevel, _peakLevel);
    }

    public override void OnDestroy()
    {
        Slot.ActiveChanged -= OnSlotActiveChanged;
        SetMetering(false);
        base.OnDestroy();
    }

    private void OnSlotActiveChanged(Slot slot)
    {
        if (!IsDestroyed && !slot.IsActive)
            SetMetering(false);
    }

    // at most one subscription. if the default device changes, move it to the new one so the old device isn't left open
    private void SetMetering(bool on)
    {
        var wanted = on ? Engine.Current?.AudioSystem?.DefaultAudioInput : null;
        if (ReferenceEquals(wanted, _metered))
            return;
        _metered?.RemoveSubscriber();
        _metered = wanted;
        _metered?.AddSubscriber();
    }

    private void PaintMeter(float level, float peak)
    {
        bool moved = false;

        if (_meterFill != null && !_meterFill.IsDestroyed && MathF.Abs(level - _shownLevel) > MeterEpsilon)
        {
            _shownLevel = level;
            _meterFill.AnchorMax.Value = new float2(Clamp01(level), 1f);
            moved = true;
        }

        if (_meterPeak != null && !_meterPeak.IsDestroyed && MathF.Abs(peak - _shownPeak) > MeterEpsilon)
        {
            _shownPeak = peak;
            float at = Clamp01(peak);
            _meterPeak.AnchorMin.Value = new float2(at, 0f);
            _meterPeak.AnchorMax.Value = new float2(at, 1f);
            // pull the marker back into the bar near the right end so it never hangs off the rounded cap -xlinka
            _meterPeak.OffsetMin.Value = new float2(-PeakWidth * at, 0f);
            _meterPeak.OffsetMax.Value = new float2(PeakWidth * (1f - at), 0f);
            moved = true;
        }

        if (moved)
            Repaint();
    }

    private void SetMode(VoiceMode mode)
    {
        var user = World?.LocalUser;
        if (user == null || user.IsDestroyed)
            return;
        // picking a range also unmutes
        EngineSettings.MicrophoneMuted = false;
        user.VoiceMode = mode;
        _stateKnown = false;
    }

    private void ToggleMute()
    {
        EngineSettings.MicrophoneMuted = !EngineSettings.MicrophoneMuted;
        _stateKnown = false;
    }

    private static void Paint(Button button, bool on, bool allowed, in color lit, bool standby = false)
    {

        // I don't understand how Shade() is supposed to work, so a direct multiply will have to do
        color normal = !allowed ? DashTheme.Field : on ? lit : lit * 0.25f;
        color hover = !allowed ? DashTheme.Field : on ? lit * 1.05f : lit * 0.30f;
        color pressed = !allowed ? DashTheme.Field : on ? lit * 0.95f : lit * 0.20f;

        foreach (var driver in button.StateTints)
        {
            if (driver == null || driver.IsDestroyed)
                continue;
            driver.RestColor.SetValueSilently(normal);
            driver.HoverColor.SetValueSilently(hover);
            driver.PushedColor.SetValueSilently(pressed);
            driver.DisabledColor.SetValueSilently(DashTheme.Field);
            driver.Apply();
        }
        var glyph = button.Slot?.FindChild("Icon", recursive: false)?.GetComponent<Image>();

        if (glyph != null && !glyph.IsDestroyed)
        {

            // glyph.Tint.Value = !allowed ? DashTheme.TextMuted : on ? WidgetScreen.OnFill(normal) : standby ? lit : color.White;
            glyph.Tint.Value = !allowed ? DashTheme.TextMuted : (on ? color.Black : (standby ? lit : color.White));
        }
    }

    // same step as the accent ramp on whatever hue the button is lit with, so every range reacts to hover the same
    // linear values, the ramp was measured there
    private static color Shade(in color value, float amount)
        => new color(Clamp01(value.r + amount), Clamp01(value.g + amount), Clamp01(value.b + amount), value.a);

    private static float Clamp01(float value) => value < 0f ? 0f : (value > 1f ? 1f : value);
}
