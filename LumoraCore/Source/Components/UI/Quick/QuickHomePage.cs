// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Audio;
using Lumora.Core.Input;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
[UserspaceOnly]
public sealed class QuickHomePage : QuickPage
{
    private const float ExploreTop = 28f;
    private const float ExploreHeight = 108f;
    private const float ActionsHeadingTop = 148f;
    private const float ActionsTop = 176f;
    private const float ActionsHeight = 96f;
    private const float ControlsTop = 286f;
    private const float ControlsHeight = 72f;
    private const float TileGap = 12f;
    private const float MicButton = 44f;
    private const float MicSplit = 0.37f;
    private const float VolumeSplit = 0.70f;
    private const float PopoverPad = 8f;
    private const float PopoverRow = 40f;
    // the slider's handle, so the words and the slider centre on what is drawn
    private const float SliderHeight = 18f;

    private QuickTile? _worlds;
    private QuickTile? _avatars;
    private QuickTile? _friends;
    private QuickTile? _inventory;
    private QuickTile? _home;
    private QuickTile? _respawn;
    private QuickTile? _safety;
    private QuickTile? _calibration;
    private string? _calibrationFailure;
    private static readonly LocaleText CalibrationTitle = "Widget.BodyCalibration.Title".AsLocale("Full-body calibration");
    private static readonly LocaleText CalibrationCancel = "Widget.BodyCalibration.Cancel".AsLocale("Calibrating; click to cancel");
    private RoundedPanel? _micPlate;
    private Image? _micGlyph;
    private Text? _micState;
    private Slot? _micMore;
    private RoundedPanel? _micMorePlate;
    private Slot? _micPopover;
    private VoiceWidgetPreset? _voice;
    private ToggleSwitch? _pushToTalk;
    private Slider? _volume;
    private Text? _volumeValue;
    private ToggleSwitch? _seated;
    private Slot? _seatedSlot;
    private Button? _seatedButton;
    private static readonly LocaleText SeatedHint = "Settings.General.SeatedMode.Hint".AsLocale("Sit in VR, stand at full height");
    private static readonly LocaleText SeatedHeadsetOnly = "Widget.SeatedMode.HeadsetOnly".AsLocale("For playing in a headset");
    private Button? _micButton;

    public override LocaleText Title => QuickLocale.TitleHome;

    internal QuickTile? WorldsTile => _worlds;
    internal QuickTile? AvatarsTile => _avatars;
    internal QuickTile? FriendsTile => _friends;
    internal QuickTile? InventoryTile => _inventory;
    internal QuickTile? HomeTile => _home;
    internal QuickTile? RespawnTile => _respawn;
    internal QuickTile? SafetyTile => _safety;
    internal QuickTile? CalibrationTile => _calibration;
    public Button? MicToggle => _micButton;
    public Slot? MicMoreSlot => _micMore;
    public Slot? MicPopover => _micPopover;
    public VoiceWidgetPreset? Voice => _voice;
    public Slider? VolumeSlider => _volume;
    public Slot? SeatedSlot => _seatedSlot;
    public Slot? PushToTalkSlot { get; private set; }
    public string MicStateShown => _micState?.Content.Value ?? string.Empty;
    public bool MicPopoverOpen => _micPopover != null && !_micPopover.IsDestroyed && _micPopover.ActiveSelf.Value;

    protected override void Build(Slot root, Dashboard dash)
    {
        Heading(root, dash, "Explore", 0f, QuickLocale.Explore);
        var explore = Cells(Band(root, "ExploreTiles", ExploreTop, ExploreHeight), 4, TileGap);
        _worlds = QuickTile.Stacked(dash, explore[0], "worlds", ActionColour.Of(ActionColour.Worlds), QuickLocale.Worlds,
            () => Menu?.ShowPage(QuickMenu.Page.Worlds));
        _avatars = QuickTile.Stacked(dash, explore[1], "avatar", ActionColour.Of(ActionColour.Avatar), QuickLocale.Avatars,
            () => QuickActions.Avatars(Dash));
        _friends = QuickTile.Stacked(dash, explore[2], "friends", ActionColour.Of(ActionColour.Friends), QuickLocale.Friends,
            () => QuickActions.Friends(Dash));
        _inventory = QuickTile.Stacked(dash, explore[3], "inventory", ActionColour.Of(ActionColour.Inventory), QuickLocale.Inventory,
            () => QuickActions.Inventory(Dash));

        Heading(root, dash, "Actions", ActionsHeadingTop, QuickLocale.Actions);
        var actions = Cells(Band(root, "ActionTiles", ActionsTop, ActionsHeight), 4, TileGap);
        _home = QuickTile.Stacked(dash, actions[0], "home", ActionColour.Of(ActionColour.GoHome), QuickLocale.Home,
            () => QuickActions.GoHome());
        _respawn = QuickTile.Stacked(dash, actions[1], "refresh", ActionColour.Of(ActionColour.Respawn), QuickLocale.Respawn,
            () => QuickActions.Respawn());
        _safety = QuickTile.Stacked(dash, actions[2], "shield", ActionColour.Of(ActionColour.Safety), QuickLocale.Safety,
            () => Menu?.ShowPage(QuickMenu.Page.Safety));
        _calibration = QuickTile.Stacked(dash, actions[3], "pose", ActionColour.Of(ActionColour.Calibrate), CalibrationTitle, PressCalibration);

        var controls = Band(root, "Controls", ControlsTop, ControlsHeight);
        controls.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(controls, DashTheme.GlassCard, DashTheme.Outline, DashTheme.RadiusCard);
        BuildMic(dash, SettingsUI.Child(controls, "Mic", float2.Zero, new float2(MicSplit, 1f), float2.Zero, float2.Zero));
        Divider(controls, MicSplit);
        BuildVolume(dash, SettingsUI.Child(controls, "Volume", new float2(MicSplit, 0f), new float2(VolumeSplit, 1f), float2.Zero, float2.Zero));
        Divider(controls, VolumeSplit);
        BuildSeated(dash, SettingsUI.Child(controls, "Seated", new float2(VolumeSplit, 0f), float2.One, float2.Zero, float2.Zero));
        _micPopover = BuildMicPopover(dash, root);
    }

    private void PressCalibration()
    {
        _calibrationFailure = null;
        QuickActions.ToggleCalibration(World, failure =>
        {
            if (IsDestroyed)
                return;
            _calibrationFailure = failure;
            Poll();
        });
    }

    private static void Divider(Slot controls, float at)
    {
        var rule = SettingsUI.Child(controls, "Rule", new float2(at, 0f), new float2(at, 1f), new float2(-0.5f, 16f), new float2(0.5f, -16f));
        rule.AttachComponent<Image>().Tint.Value = DashTheme.OutlineStrong;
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

    // the switch's own on and off word, the row's label already says what it is
    private static void HideWord(Slot host)
    {
        var word = host.FindChild("State", recursive: false);
        if (word != null)
            word.ActiveSelf.Value = false;
    }

    private void BuildMic(Dashboard dash, Slot host)
    {
        var square = SettingsUI.Child(host, "Toggle", new float2(0f, 0.5f), new float2(0f, 0.5f),
            new float2(QuickTile.RowInset, -MicButton * 0.5f), new float2(QuickTile.RowInset + MicButton, MicButton * 0.5f));
        square.AttachComponent<DrawBatchRoot>();
        _micPlate = SettingsUI.Panel(square, DashTheme.Field, color.Transparent, DashTheme.RadiusControl + 2f);
        _micGlyph = GlyphAt(square, dash, "Glyph", "mic", DashTheme.Text, new float2(0.5f, 0.5f), new float2(-11f, -11f), new float2(11f, 11f));
        var toggle = square.AttachComponent<RoundedButton>();
        toggle.CornerRadius.Value = DashTheme.RadiusControl + 2f;
        toggle.Clicked += (_, _) => ToggleMute();
        _micButton = toggle;

        float left = QuickTile.RowInset + MicButton + 12f;
        _micMore = SettingsUI.Child(host, "More", float2.Zero, float2.One, new float2(left - 6f, 10f), new float2(-10f, -10f));
        _micMore.AttachComponent<DrawBatchRoot>();
        _micMorePlate = SettingsUI.Panel(_micMore, color.Transparent, color.Transparent, DashTheme.RadiusControl);
        var micLines = QuickCentre.Column(_micMore, "Lines", 4f, 6f, 30f);
        var title = QuickCentre.Shrink(QuickCentre.Word(micLines, "Title", Semibold(dash), DashTheme.FontBody, DashTheme.Text,
            TextHorizontalAlignment.Left));
        LocaleTextRegistry.Bind(title, QuickLocale.Microphone);
        _micState = QuickCentre.Shrink(QuickCentre.Word(micLines, "State", Regular(dash), DashTheme.FontSmall, DashTheme.TextDim,
            TextHorizontalAlignment.Left));
        GlyphAt(_micMore, dash, "Chevron", "chevron-down", DashTheme.TextDim, new float2(1f, 0.5f), new float2(-24f, -6f), new float2(-10f, 6f));
        var more = _micMore.AttachComponent<RoundedButton>();
        more.CornerRadius.Value = DashTheme.RadiusControl;
        more.Tip.Value = QuickLocale.MicMore.Resolve();
        more.Clicked += (_, _) => SetMicPopover(!MicPopoverOpen);
        more.HoverEntered += _ => SettingsUI.SetFill(_micMorePlate, DashTheme.GlassCardHover);
        more.HoverExited += _ => SettingsUI.SetFill(_micMorePlate, MicPopoverOpen ? DashTheme.AccentSoft : color.Transparent);
    }

    private Slot BuildMicPopover(Dashboard dash, Slot root)
    {
        float width = VoiceWidgetPreset.ControlsWidth + PopoverPad * 2f;
        float height = PopoverPad * 3f + PopoverRow * 2f;
        var popover = SettingsUI.Child(root, "MicPopover", new float2(0f, 1f), new float2(0f, 1f),
            new float2(0f, -(ControlsTop - 8f)), new float2(width, -(ControlsTop - 8f - height)));
        popover.AttachComponent<DrawBatchRoot>().OverlayLevel = 2;
        SettingsUI.Panel(popover, DashTheme.Panel, DashTheme.OutlineStrong, DashTheme.RadiusPanel);
        popover.AttachComponent<PointerElement>();

        var strip = SettingsUI.Child(popover, "Voice", new float2(0f, 1f), new float2(1f, 1f),
            new float2(PopoverPad, -(PopoverPad + PopoverRow)), new float2(-PopoverPad, -PopoverPad));
        strip.AttachComponent<DrawBatchRoot>().OverlayLevel = 3;
        _voice = strip.AttachComponent<VoiceWidgetPreset>();
        _voice.Quiet = false;
        _voice.ShowMeter = false;
        _voice.MinSize.Value = new float2(VoiceWidgetPreset.ControlsWidth, 32f);
        _voice.PreferredSize.Value = new float2(VoiceWidgetPreset.ControlsWidth, PopoverRow);
        _voice.Background.Value = color.Transparent;
        _voice.BorderColor.Value = color.Transparent;

        var row = SettingsUI.Child(popover, "PushToTalk", new float2(0f, 1f), new float2(1f, 1f),
            new float2(PopoverPad, -(PopoverPad * 2f + PopoverRow * 2f)), new float2(-PopoverPad, -(PopoverPad * 2f + PopoverRow)));
        row.AttachComponent<DrawBatchRoot>().OverlayLevel = 3;
        PushToTalkSlot = row;
        var plate = SettingsUI.Panel(row, color.Transparent, color.Transparent, DashTheme.RadiusControl);
        var label = SettingsUI.Label(row, "Label", Semibold(dash), DashTheme.FontSmall, DashTheme.Text, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(10f, 0f), new float2(-(ToggleSwitch.TrackWidth + 18f), 0f), shrinkToFit: true);
        LocaleTextRegistry.Bind(label, QuickLocale.PushToTalk);
        label.HitTarget.Value = false;
        var switchHost = SettingsUI.Child(row, "Switch", new float2(1f, 0.5f), new float2(1f, 0.5f),
            new float2(-(ToggleSwitch.TrackWidth + 10f), -14f), new float2(-10f, 14f));
        _pushToTalk = ToggleSwitch.Build(switchHost, Regular(dash));
        HideWord(switchHost);
        var button = row.AttachComponent<RoundedButton>();
        button.CornerRadius.Value = DashTheme.RadiusControl;
        button.Tip.Value = QuickLocale.PushToTalkHint.Resolve();
        button.Clicked += (_, _) =>
        {
            EngineSettings.MicMode = EngineSettings.MicMode == MicMode.PushToTalk ? MicMode.Open : MicMode.PushToTalk;
            Poll();
        };
        button.HoverEntered += _ => SettingsUI.SetFill(plate, DashTheme.GlassCardHover);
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
            SettingsUI.SetFill(_micMorePlate, open ? DashTheme.AccentSoft : color.Transparent);
        if (open)
            Poll();
    }

    internal void OnDashPress(Slot? slot)
    {
        if (MicPopoverOpen && !(QuickMenu.Within(slot, _micPopover) || QuickMenu.Within(slot, _micMore)))
            SetMicPopover(false);
    }

    protected override void OnHidden() => SetMicPopover(false);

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
        GlyphAt(host, dash, "Glyph", "volume", ActionColour.Of(ActionColour.Volume), new float2(0f, 0.5f), new float2(16f, -13f), new float2(42f, 13f));
        var column = QuickCentre.Column(host, "Lines", 6f, 54f, 16f);
        var words = QuickCentre.Strip(column, "Words", 8f, Helio.UI.Layout.MainAxisAlignment.SpaceBetween);
        var title = QuickCentre.Word(words, "Title", Semibold(dash), DashTheme.FontBody, DashTheme.Text, TextHorizontalAlignment.Left);
        LocaleTextRegistry.Bind(title, QuickLocale.Volume);
        _volumeValue = QuickCentre.Word(words, "Value", Semibold(dash), DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Right);

        var sliderHost = QuickCentre.Box(column, "Slider", 0f, SliderHeight);
        var range = SettingsCatalog.MasterVolume;
        var builder = new UIBuilder(sliderHost);
        builder.ForegroundColor(ActionColour.Of(ActionColour.Volume));
        _volume = builder.Slider(EngineSettings.MasterVolume, range.Min, range.Max, null, DashTheme.Field);
        var rect = SettingsUI.Rect(_volume.Slot);
        rect.AnchorMin.Value = float2.Zero;
        rect.AnchorMax.Value = float2.One;
        rect.OffsetMin.Value = float2.Zero;
        rect.OffsetMax.Value = float2.Zero;
        var handle = _volume.Slot.FindChild("HandleArea", recursive: false)
            ?.FindChild("Handle", recursive: false)?.GetComponent<ArcSegment>();
        if (handle != null)
            _volume.AddStateTint(handle.Tint, DashTheme.OnAccent);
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

    private void BuildSeated(Dashboard dash, Slot host)
    {
        _seatedSlot = host;
        host.AttachComponent<DrawBatchRoot>();
        GlyphAt(host, dash, "Glyph", "seated", ActionColour.Of(ActionColour.Seated), new float2(0f, 0.5f), new float2(16f, -13f), new float2(42f, 13f));
        var title = QuickCentre.Ink(SettingsUI.Label(host, "Title", Semibold(dash), DashTheme.FontBody, DashTheme.Text, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(52f, 0f), new float2(-(ToggleSwitch.TrackWidth + 22f), 0f), shrinkToFit: true));
        LocaleTextRegistry.Bind(title, QuickLocale.Seated);
        title.HitTarget.Value = false;
        var switchHost = SettingsUI.Child(host, "Switch", new float2(1f, 0.5f), new float2(1f, 0.5f),
            new float2(-(ToggleSwitch.TrackWidth + 16f), -14f), new float2(-16f, 14f));
        _seated = ToggleSwitch.Build(switchHost, Regular(dash));
        HideWord(switchHost);
        var button = host.AttachComponent<Button>();
        _seatedButton = button;
        button.Clicked += (_, _) =>
        {
            SeatedMode.SetEnabled(!SeatedMode.Enabled);
            Poll();
        };
    }

    protected override void Poll()
    {
        if (_worlds == null)
            return;
        _friends?.SetBadge(QuickMenu.SocialBadge());
        _respawn?.SetAvailable(QuickActions.CanRespawn ? null : WidgetLocale.NoWorld.Resolve());
        PollCalibration();
        PollMic();
        if (_volume != null && !_volume.Pushed.Value)
        {
            var range = SettingsCatalog.MasterVolume;
            ListingStyle.SetSlider(_volume, range.Min, range.Max, EngineSettings.MasterVolume);
        }
        ShowVolume();
        // turning it on measures the headset, so on a screen it only ever turns off, like the desk card
        bool headset = SeatedMode.InHeadset;
        _seated?.SetValue(SeatedMode.Enabled, headset || SeatedMode.Enabled);
        if (_seatedButton != null)
        {
            string tip = (headset ? SeatedHint : SeatedHeadsetOnly).Resolve();
            if (_seatedButton.Tip.Value != tip)
                _seatedButton.Tip.Value = tip;
        }
        _pushToTalk?.SetValue(EngineSettings.MicMode == MicMode.PushToTalk, true);
    }

    // greyed with the card's own reason on a screen, lit while one runs, a refusal stays under the word till the next press
    private void PollCalibration()
    {
        if (_calibration == null)
            return;
        bool running = QuickActions.Calibrating;
        string? why = QuickActions.CalibrationUnavailable;
        _calibration.SetLit(running);
        _calibration.SetAvailable(why);
        string note = why ?? (running ? CalibrationCancel.Resolve() : _calibrationFailure ?? string.Empty);
        _calibration.SetNote(note);
    }

    private void PollMic()
    {
        if (_micPlate == null || _micGlyph == null || _micState == null || Dash == null)
            return;
        bool live = MicLive(World);
        var hue = live ? ActionColour.Of(ActionColour.MicLive) : ActionColour.Destroy;
        SettingsUI.SetPaint(_micPlate, hue.WithAlpha(0.22f), hue.WithAlpha(0.6f), 1.25f);
        var icon = Dash.IconProvider(live ? "mic" : "mute");
        if (!ReferenceEquals(_micGlyph.Texture.Target, icon))
            _micGlyph.Texture.Target = icon;
        SettingsUI.SetTint(_micGlyph, hue);
        var state = !live ? QuickLocale.MicMuted : EngineSettings.MicMode == MicMode.PushToTalk ? QuickLocale.MicHold : QuickLocale.MicOn;
        ListingStyle.SetText(_micState, state.Resolve());
        ListingStyle.SetTextColor(_micState, live ? DashTheme.TextDim : DashTheme.Negative);
    }
}
