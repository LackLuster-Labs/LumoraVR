// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Audio;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

public sealed partial class QuickHomePage
{
    private const float ControlsHeight = 54f;
    private const float ControlsInset = 10f;
    private const float MicButton = 36f;
    private const float MicSplit = 0.4f;
    private const float PopoverPad = 8f;
    private const float PopoverRow = 40f;
    private const float PopoverWidth = 296f;
    private const float PopoverHeight = PopoverPad * 3f + QuickVoiceRanges.Height + PopoverRow;
    private const float SliderHeight = 18f;

    private Slot? _controls;
    private RoundedPanel? _micPlate;
    private Image? _micGlyph;
    private Text? _micState;
    private Slot? _micMore;
    private RoundedPanel? _micMorePlate;
    private Slot? _micPopover;
    private QuickVoiceRanges? _ranges;
    private ToggleSwitch? _pushToTalk;
    private Slider? _volume;
    private Text? _volumeValue;
    private Button? _micButton;

    public Button? MicToggle => _micButton;
    public Slot? MicMoreSlot => _micMore;
    public Slot? MicPopover => _micPopover;
    internal QuickVoiceRanges? VoiceRanges => _ranges;
    public Slider? VolumeSlider => _volume;
    public Slot? PushToTalkSlot { get; private set; }
    public string MicStateShown => _micState?.Content.Value ?? string.Empty;
    public bool MicPopoverOpen => _micPopover != null && !_micPopover.IsDestroyed && _micPopover.ActiveSelf.Value;

    private void BuildControls(Dashboard dash, Slot root)
    {
        _controls = Band(root, "Controls", 0f, ControlsHeight);
        _controls.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(_controls, BigPaint.Card, BigPaint.CardRim, DashTheme.RadiusCard);
        BuildMic(dash, SettingsUI.Child(_controls, "Mic", float2.Zero, new float2(MicSplit, 1f), float2.Zero, float2.Zero));
        var rule = SettingsUI.Child(_controls, "Rule", new float2(MicSplit, 0f), new float2(MicSplit, 1f), new float2(-0.5f, 13f), new float2(0.5f, -13f));
        rule.AttachComponent<Image>().Tint.Value = BigPaint.CardRim;
        BuildVolume(dash, SettingsUI.Child(_controls, "Volume", new float2(MicSplit, 0f), float2.One, float2.Zero, float2.Zero));
        _micPopover = BuildMicPopover(dash, root);
    }

    private void LayControls(float top)
    {
        SettingsUI.SetOffsets(SettingsUI.Rect(_controls!), new float2(0f, -(top + ControlsHeight)), new float2(0f, -top));
        var rect = SettingsUI.Rect(_micPopover!);
        float width = MathF.Min(PopoverWidth, _laidWidth);
        float left = MathF.Min(ControlsInset + MicButton + 4f, _laidWidth - width);
        float bottom = top - 6f >= PopoverHeight ? top - 6f : top + ControlsHeight + 6f + PopoverHeight;
        SettingsUI.SetOffsets(rect, new float2(left, -bottom), new float2(left + width, -(bottom - PopoverHeight)));
    }

    private static Image GlyphAt(Slot parent, Dashboard dash, string name, string icon, in color tint, in float2 anchor, in float2 min, in float2 max)
    {
        var slot = SettingsUI.Child(parent, name, anchor, anchor, min, max);
        var image = slot.AttachComponent<Image>();
        image.Texture.Target = dash.IconProvider(icon);
        image.PreserveAspect.Value = true;
        image.HitTarget.Value = false;
        image.Tint.Value = tint;
        return image;
    }

    private static void HideWord(Slot host)
    {
        var word = host.FindChild("State", recursive: false);
        if (word != null)
            word.ActiveSelf.Value = false;
    }

    private void BuildMic(Dashboard dash, Slot host)
    {
        var square = SettingsUI.Child(host, "Toggle", new float2(0f, 0.5f), new float2(0f, 0.5f),
            new float2(ControlsInset, -MicButton * 0.5f), new float2(ControlsInset + MicButton, MicButton * 0.5f));
        square.AttachComponent<DrawBatchRoot>();
        _micPlate = SettingsUI.Panel(square, DashTheme.Field, color.Transparent, DashTheme.RadiusControl);
        _micGlyph = GlyphAt(square, dash, "Glyph", "mic", DashTheme.Text, new float2(0.5f, 0.5f), new float2(-8.5f, -8.5f), new float2(8.5f, 8.5f));
        var toggle = square.AttachComponent<RoundedButton>();
        toggle.CornerRadius.Value = DashTheme.RadiusControl;
        toggle.Clicked += (_, _) => ToggleMute();
        _micButton = toggle;

        float left = ControlsInset + MicButton + 4f;
        _micMore = SettingsUI.Child(host, "More", float2.Zero, float2.One, new float2(left, 7f), new float2(-7f, -7f));
        _micMore.AttachComponent<DrawBatchRoot>();
        _micMorePlate = SettingsUI.Panel(_micMore, color.Transparent, color.Transparent, DashTheme.RadiusControl);
        var lines = QuickCentre.Column(_micMore, "Lines", 2f, 7f, 22f);
        var title = Small(QuickCentre.Word(lines, "Title", Semibold(dash), DashTheme.FontSmall, DashTheme.Text, TextHorizontalAlignment.Left));
        LocaleTextRegistry.Bind(title, QuickLocale.Microphone);
        _micState = Small(QuickCentre.Word(lines, "State", Regular(dash), DashTheme.FontLabel, DashTheme.TextDim, TextHorizontalAlignment.Left));
        GlyphAt(_micMore, dash, "Chevron", "chevron-down", DashTheme.TextMuted, new float2(1f, 0.5f), new float2(-18f, -5f), new float2(-8f, 5f));
        var more = _micMore.AttachComponent<RoundedButton>();
        more.CornerRadius.Value = DashTheme.RadiusControl;
        LocaleTextRegistry.Bind(more.Tip, QuickLocale.MicMore);
        more.Clicked += (_, _) => SetMicPopover(!MicPopoverOpen);
        more.HoverEntered += _ => SettingsUI.SetFill(_micMorePlate, BigPaint.CardHover);
        more.HoverExited += _ => SettingsUI.SetFill(_micMorePlate, MicPopoverOpen ? BigPaint.On(DashTheme.Accent) : color.Transparent);
    }

    private static Text Small(Text text)
    {
        QuickCentre.Shrink(text).AutoSizeFloor.Value = LeastText;
        return text;
    }

    private Slot BuildMicPopover(Dashboard dash, Slot root)
    {
        var popover = SettingsUI.Child(root, "MicPopover", new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero);
        // has to sort after tiles made later too, the last slot in order gets the press - xlinka
        popover.OrderOffset.Value = 100;
        popover.AttachComponent<DrawBatchRoot>().OverlayLevel = 2;
        SettingsUI.Panel(popover, DashTheme.Panel, BigPaint.CardRim, DashTheme.RadiusCard);
        popover.AttachComponent<PointerElement>();

        var strip = SettingsUI.Child(popover, "Voice", new float2(0f, 1f), new float2(1f, 1f),
            new float2(PopoverPad, -(PopoverPad + QuickVoiceRanges.Height)), new float2(-PopoverPad, -PopoverPad));
        strip.AttachComponent<DrawBatchRoot>().OverlayLevel = 3;
        _ranges = new QuickVoiceRanges(dash, strip, LeastText, () => World);

        var row = SettingsUI.Child(popover, "PushToTalk", new float2(0f, 1f), new float2(1f, 1f),
            new float2(PopoverPad, -(PopoverHeight - PopoverPad)), new float2(-PopoverPad, -(PopoverPad * 2f + QuickVoiceRanges.Height)));
        row.AttachComponent<DrawBatchRoot>().OverlayLevel = 3;
        PushToTalkSlot = row;
        var plate = SettingsUI.Panel(row, color.Transparent, color.Transparent, DashTheme.RadiusControl);
        var label = SettingsUI.Label(row, "Label", Semibold(dash), DashTheme.FontSmall, DashTheme.Text, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(10f, 0f), new float2(-(ToggleSwitch.TrackWidth + 18f), 0f), shrinkToFit: true);
        label.AutoSizeFloor.Value = LeastText;
        LocaleTextRegistry.Bind(label, QuickLocale.PushToTalk);
        label.HitTarget.Value = false;
        var switchHost = SettingsUI.Child(row, "Switch", new float2(1f, 0.5f), new float2(1f, 0.5f),
            new float2(-(ToggleSwitch.TrackWidth + 10f), -14f), new float2(-10f, 14f));
        _pushToTalk = ToggleSwitch.Build(switchHost, Regular(dash));
        HideWord(switchHost);
        var button = row.AttachComponent<RoundedButton>();
        button.CornerRadius.Value = DashTheme.RadiusControl;
        LocaleTextRegistry.Bind(button.Tip, QuickLocale.PushToTalkHint);
        button.Clicked += (_, _) =>
        {
            EngineSettings.MicMode = EngineSettings.MicMode == MicMode.PushToTalk ? MicMode.Open : MicMode.PushToTalk;
            Poll();
        };
        button.HoverEntered += _ => SettingsUI.SetFill(plate, BigPaint.CardHover);
        button.HoverExited += _ => SettingsUI.SetFill(plate, color.Transparent);
        popover.ActiveSelf.Value = false;
        return popover;
    }

    public void SetMicPopover(bool open)
    {
        if (_micPopover == null || _micPopover.IsDestroyed)
            return;
        ListingStyle.SetActive(_micPopover, open);
        if (_micMorePlate != null)
            SettingsUI.SetFill(_micMorePlate, open ? BigPaint.On(DashTheme.Accent) : color.Transparent);
        if (open)
            Poll();
    }

    internal void OnDashPress(Slot? slot)
    {
        if (MicPopoverOpen && !(QuickMenu.Within(slot, _micPopover) || QuickMenu.Within(slot, _micMore)))
            SetMicPopover(false);
    }

    public static bool MicLive(World? userspace)
    {
        var user = userspace?.LocalUser;
        return !EngineSettings.MicrophoneMuted && user != null && user.ActiveVoiceMode != VoiceMode.Mute;
    }

    private void ToggleMute()
    {
        EngineSettings.MicrophoneMuted = !EngineSettings.MicrophoneMuted;
        Poll();
    }

    private void BuildVolume(Dashboard dash, Slot host)
    {
        var hue = ActionColour.Of(ActionColour.Volume);
        GlyphAt(host, dash, "Glyph", "volume", hue, new float2(0f, 0.5f), new float2(13f, -9f), new float2(31f, 9f));
        // the slider knob sticks out past both ends of its track, the inset lines the words up with the track - xlinka
        var column = QuickCentre.Column(host, "Lines", 0f, 33f, 5f);
        var words = QuickCentre.Strip(column, "Words", 8f, Helio.UI.Layout.MainAxisAlignment.SpaceBetween);
        var inset = words.GetComponent<Helio.UI.Layout.HorizontalLayout>()!;
        inset.PaddingLeft.Value = 9f;
        inset.PaddingRight.Value = 9f;
        var title = QuickCentre.Word(words, "Title", Semibold(dash), DashTheme.FontSmall, DashTheme.Text, TextHorizontalAlignment.Left);
        LocaleTextRegistry.Bind(title, QuickLocale.Volume);
        _volumeValue = QuickCentre.Word(words, "Value", Regular(dash), DashTheme.FontLabel, DashTheme.TextDim, TextHorizontalAlignment.Right);

        var sliderHost = QuickCentre.Box(column, "Slider", 0f, SliderHeight);
        var range = SettingsCatalog.MasterVolume;
        var builder = new UIBuilder(sliderHost);
        builder.ForegroundColor(hue);
        // a typed level past the end is only shown, the knob stops at the end and nothing is written till it is moved - xlinka
        _volume = builder.Slider(System.Math.Clamp(EngineSettings.MasterVolume, range.Min, range.Max), range.Min, range.Max, null, DashTheme.Field);
        var rect = SettingsUI.Rect(_volume.Slot);
        rect.AnchorMin.Value = float2.Zero;
        rect.AnchorMax.Value = float2.One;
        rect.OffsetMin.Value = float2.Zero;
        rect.OffsetMax.Value = float2.Zero;
        var handle = _volume.Slot.FindChild("HandleArea", recursive: false)
            ?.FindChild("Handle", recursive: false)?.GetComponent<ArcSegment>();
        if (handle != null)
            _volume.AddStateTint(handle.Tint, DashTheme.OnAccent);
        foreach (var bar in _volume.Slot.GetComponentsInChildren<Image>())
            bar.CornerRadius.Value = 3f;
        _volume.ValueChanged += (_, value) =>
        {
            EngineSettings.MasterVolume = range.Clamp(value);
            ShowVolume();
        };
    }

    private void ShowVolume()
    {
        if (_volumeValue != null)
            ListingStyle.SetText(_volumeValue, $"{EngineSettings.MasterVolume * 100f:0}%");
    }

    private void PollControls()
    {
        PollMic();
        if (_volume != null && !_volume.Pushed.Value)
        {
            var range = SettingsCatalog.MasterVolume;
            ListingStyle.SetSlider(_volume, range.Min, range.Max, EngineSettings.MasterVolume);
        }
        ShowVolume();
        _pushToTalk?.SetValue(EngineSettings.MicMode == MicMode.PushToTalk, true);
        if (MicPopoverOpen)
            _ranges?.Show();
    }

    private void PollMic()
    {
        if (_micPlate == null || _micGlyph == null || _micState == null || Dash == null)
            return;
        
        bool live = MicLive(World);
        var mode = World?.LocalUser?.ActiveVoiceMode ?? (live ? VoiceMode.Normal : VoiceMode.Mute);
        
        var hue = DashTheme.GetVoiceModeColor(mode);
        SettingsUI.SetPaint(_micPlate, BigPaint.On(hue), BigPaint.OnRim(hue));
        
        var icon = Dash.IconProvider(DashTheme.GetVoiceModeIcon(mode));
        if (!ReferenceEquals(_micGlyph.Texture.Target, icon))
            _micGlyph.Texture.Target = icon;
        
        SettingsUI.SetTint(_micGlyph, hue);
        var state = !live ? QuickLocale.MicMuted : EngineSettings.MicMode == MicMode.PushToTalk ? QuickLocale.MicHold : QuickLocale.MicOn;
        ListingStyle.SetText(_micState, state.Resolve());
        ListingStyle.SetTextColor(_micState, live ? DashTheme.TextDim : DashTheme.NegativeHover);
    }
}
