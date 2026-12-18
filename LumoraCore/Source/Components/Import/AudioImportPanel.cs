// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Helio.UI;
using Lumora.Audio;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Audio;
using Lumora.Core.Components.Media;
using Lumora.Core.Components.UI;
using Lumora.Core.Localization;
using Lumora.Core.Logging;
using Lumora.Core.Math;
using GroupKind = Lumora.Core.Audio.AudioMixGroup;

namespace Lumora.Core.Components.Import;

[ComponentCategory("Assets/Import")]
public sealed class AudioImportPanel : ImportPanel
{
    public readonly Sync<AudioImportForm> Form;
    public readonly Sync<bool> Spatial;
    // false leaves the kind to each clip's length
    public readonly Sync<bool> KindChosen;
    public readonly Sync<GroupKind> Kind;
    public readonly Sync<bool> Loop;
    public readonly Sync<bool> PlayOnArrival;
    public readonly Sync<bool> Normalize;
    // slider position 0..1, applied as its square like the player's own slider
    public readonly Sync<float> Volume;

    protected override LocaleText TitleText => AudioImportLocale.Title;
    protected override float2 CanvasSize => new float2(540f, 720f);
    protected override float PhysicalHeight => 0.58f;

    private const float Pad = 16f;
    private const int BarCount = 64;
    private const double MusicSeconds = 10.0;
    // past this the file isnt decoded whole for its shape, a long recording is hundreds of MB of samples for one row
    // of bars. sampled instead
    private const long ReadLimitBytes = 24L * 1024 * 1024;
    // a long clips bars, this many short stretches per bar, each this many frames, loudest one drawn
    private const int SampledStretches = 4;
    private const int StretchFrames = 2048;
    private const float NormalizePeakDb = -1f;

    private static readonly color CardFill = MediaLook.Card;
    private static readonly color BarRest = DashTheme.Accent.WithAlpha(0.32f);
    private static readonly color BarPlayed = DashTheme.Accent;

    private sealed class ClipInfo
    {
        public string Source = "";
        public string Name = "";
        public string Extension = "";
        public bool Remote;
        public bool Playable;
        // clip decoders can't read it so it comes in as a video player, which plays sound from anything the video
        // decoder takes
        public bool ViaVideo;
        public bool Read;
        public LocaleText? Problem;
        public double Duration;
        public int Channels;
        public int SampleRate;
        public float PeakDb = float.NegativeInfinity;
        public float[]? Bars;
        public long Bytes;

        public GroupKind Guess => !Extension.Equals(".wav", StringComparison.OrdinalIgnoreCase) && Duration >= MusicSeconds
            ? GroupKind.Media : GroupKind.Effects;
    }

    private sealed class Choice
    {
        public Slot Slot = null!;
        public RoundedPanel Panel = null!;
        public Button Button = null!;
        public Text Text = null!;
        public Text? Detail;
        public RoundedPanel? Badge;
        public Image? Mark;
        public RoundedPanel? Dot;
        public RoundedPanel? Track;
        public Slot? Knob;
    }

    private readonly List<ClipInfo> _clips = new();
    private bool _reading;
    private int _shown;

    private IAssetProvider<FontSet>? _font;
    private Text? _title, _meta, _waveNote, _counter, _status, _hint, _volumeValue, _sectionNote;
    private Image? _playIcon, _stopIcon;
    private RoundedPanel? _playPlate;
    private Button? _playButton, _prev, _next;
    private readonly List<RoundedPanel> _bars = new();
    private Choice? _player, _orb, _fromObject, _everywhere, _effect, _music, _loop, _arrive, _normalize, _import;
    private Text? _heardLabel, _kindLabel, _volumeLabel;
    private MediaPaneSlider? _volume;
    private int _barsLit = -1;

    private Slot? _previewSlot;
    private StaticAudioClip? _previewClip;
    private AudioCuePlayer? _previewCue;
    private AudioOutput? _previewOutput;
    private int _previewIndex = -1;
    private double _previewStart;
    private bool _previewing;

    public AudioImportPanel()
    {
        Form = new Sync<AudioImportForm>(this, AudioImportForm.Player);
        Spatial = new Sync<bool>(this, true);
        KindChosen = new Sync<bool>(this, false);
        Kind = new Sync<GroupKind>(this, GroupKind.Effects);
        Loop = new Sync<bool>(this, false);
        PlayOnArrival = new Sync<bool>(this, false);
        Normalize = new Sync<bool>(this, false);
        Volume = new Sync<float>(this, 1f);
    }

    protected override void OpenRoot(UIBuilder ui)
    {
        Collect();
        _font = ui.Style.Font;
        _bars.Clear();
        _barsLit = -1;
        var page = ui.Root;
        BuildCard(page);
        BuildForm(page);
        BuildPlayback(page);
        BuildActions(page);
        Repaint();
        StartReading();
    }

    private void Collect()
    {
        if (_clips.Count > 0)
            return;
        foreach (var source in Paths)
        {
            bool remote = IsRemote(source);
            string extension = Extension(source);
            _clips.Add(new ClipInfo
            {
                Source = source,
                Name = NameFor(source),
                Extension = extension,
                Remote = remote,
                Playable = AudioDecoders.IsSupportedExtension(extension),
                ViaVideo = !AudioDecoders.IsSupportedExtension(extension) && ImportHandlers.Video != null,
            });
        }
    }

    private void BuildCard(Slot page)
    {
        var card = Pin(page, "Clip", 6f, 162f);
        SettingsUI.Panel(card, CardFill, MediaLook.CardRim, DashTheme.RadiusCard + 2f);

        var play = SettingsUI.Child(card, "Play", new float2(0f, 1f), new float2(0f, 1f), new float2(16f, -74f), new float2(74f, -16f));
        _playPlate = SettingsUI.Panel(play, DashTheme.Accent, color.Transparent, 29f);
        _playButton = play.AttachComponent<Button>();
        _playButton.Clicked += (_, _) => { if (CanInteract) TogglePreview(); };
        var playDriver = _playButton.AddStateTint(_playPlate.Color, DashTheme.Accent, TintBlend.Replace);
        playDriver.HoverColor.Value = DashTheme.AccentHover;
        playDriver.PushedColor.Value = DashTheme.AccentPressed;
        playDriver.DisabledColor.Value = DashTheme.Field;
        _playIcon = Icon(play, "media-play", 30f, DashTheme.OnAccent);
        _stopIcon = Icon(play, "media-stop", 30f, DashTheme.OnAccent);

        bool several = _clips.Count > 1;
        float titleRight = several ? 120f : 18f;
        _title = SettingsUI.Label(card, "Title", _font, DashTheme.FontTitle, DashTheme.Text, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(90f, -46f), new float2(-titleRight, -18f));
        _meta = SettingsUI.Label(card, "Meta", _font, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(90f, -70f), new float2(-18f, -48f));

        if (several)
        {
            _prev = StepButton(card, "Prev", "back", 88f, -1);
            _next = StepButton(card, "Next", "forward", 18f, 1);
            _counter = SettingsUI.Label(card, "Counter", _font, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Center,
                new float2(1f, 1f), new float2(1f, 1f), new float2(-88f, -46f), new float2(-48f, -18f));
        }

        var wave = SettingsUI.Child(card, "Wave", float2.Zero, new float2(1f, 0f), new float2(18f, 16f), new float2(-18f, 80f));
        for (int i = 0; i < BarCount; i++)
        {
            float x0 = i / (float)BarCount, x1 = (i + 1) / (float)BarCount;
            var bar = SettingsUI.Child(wave, "Bar", new float2(x0, 0.48f), new float2(x1, 0.52f), new float2(1f, 0f), new float2(-1f, 0f));
            _bars.Add(SettingsUI.Panel(bar, BarRest, color.Transparent, 1.5f));
        }
        _waveNote = SettingsUI.FillLabel(wave, "Note", _font, DashTheme.FontSmall, DashTheme.TextMuted);
        _waveNote.WordWrap.Value = true;
    }

    private Button StepButton(Slot card, string name, string icon, float right, int step)
    {
        var slot = SettingsUI.Child(card, name, new float2(1f, 1f), new float2(1f, 1f), new float2(-right - 30f, -46f), new float2(-right, -18f));
        var panel = SettingsUI.Panel(slot, color.Transparent, color.Transparent, DashTheme.RadiusControl);
        var button = slot.AttachComponent<Button>();
        button.Clicked += (_, _) => { if (CanInteract) Step(step); };
        var driver = button.AddStateTint(panel.Color, color.Transparent, TintBlend.Replace);
        driver.HoverColor.Value = MediaLook.Hover;
        driver.PushedColor.Value = DashTheme.Accent.WithAlpha(0.24f);
        driver.DisabledColor.Value = color.Transparent;
        Icon(slot, icon, 16f, DashTheme.Text);
        return button;
    }

    private static Image Icon(Slot host, string icon, float size, in color tint)
    {
        var slot = SettingsUI.Child(host, "Icon", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f),
            new float2(-size * 0.5f, -size * 0.5f), new float2(size * 0.5f, size * 0.5f));
        var picture = slot.AttachComponent<ImageProvider>();
        picture.GenerateMipmaps.Value = false;
        picture.AllowCompression.Value = false;
        picture.MaxSizeOverride.Value = -1;
        picture.URL.Value = new Uri("res://Assets/Textures/Icons/" + icon + ".svg");
        var image = slot.AttachComponent<Image>();
        image.Texture.Target = picture;
        image.Tint.Value = tint;
        image.HitTarget.Value = false;
        return image;
    }

    private void BuildForm(Slot page)
    {
        SectionLabel(page, "BringLabel", AudioImportLocale.BringInAs, 182f);
        var left = SettingsUI.Child(page, "Player", new float2(0f, 1f), new float2(0.5f, 1f), new float2(Pad, -296f), new float2(-5f, -204f));
        var right = SettingsUI.Child(page, "Orb", new float2(0.5f, 1f), new float2(1f, 1f), new float2(5f, -296f), new float2(-Pad, -204f));
        _player = Tile(left, "media-play", AudioImportLocale.Player, AudioImportLocale.PlayerDetail, () => SetForm(AudioImportForm.Player));
        _orb = Tile(right, null, AudioImportLocale.Orb, AudioImportLocale.OrbDetail, () => SetForm(AudioImportForm.Orb));
    }

    // no icon is the orb, a plain bead
    private Choice Tile(Slot slot, string? icon, in LocaleText name, in LocaleText detail, Action onClick)
    {
        var choice = NewChoice(slot, onClick, DashTheme.RadiusCard);
        var badgeSlot = SettingsUI.Child(slot, "Badge", new float2(0f, 1f), new float2(0f, 1f), new float2(14f, -52f), new float2(50f, -16f));
        choice.Badge = SettingsUI.Panel(badgeSlot, DashTheme.AccentSoft, color.Transparent, 10f);
        if (icon != null)
            choice.Mark = Icon(badgeSlot, icon, 18f, DashTheme.Accent);
        else
            choice.Dot = SettingsUI.Panel(SettingsUI.Child(badgeSlot, "Bead", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f), new float2(-6f, -6f), new float2(6f, 6f)),
                DashTheme.Accent, color.Transparent, 6f);
        choice.Text = SettingsUI.Label(slot, "Name", _font, DashTheme.FontHeading, DashTheme.Text, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(62f, -40f), new float2(-12f, -14f));
        LocaleTextRegistry.Bind(choice.Text, in name);
        choice.Detail = SettingsUI.Label(slot, "Detail", _font, DashTheme.FontLabel, DashTheme.TextDim, TextHorizontalAlignment.Left,
            new float2(0f, 0f), new float2(1f, 1f), new float2(62f, 8f), new float2(-12f, -42f));
        choice.Detail.WordWrap.Value = true;
        choice.Detail.Ellipsis.Value = false;
        choice.Detail.VerticalAlignment.Value = TextVerticalAlignment.Top;
        LocaleTextRegistry.Bind(choice.Detail, in detail);
        return choice;
    }

    private void BuildPlayback(Slot page)
    {
        SectionLabel(page, "HowLabel", AudioImportLocale.HowItPlays, 310f);
        _sectionNote = SettingsUI.Label(page, "HowNote", _font, DashTheme.FontLabel, DashTheme.TextMuted, TextHorizontalAlignment.Right,
            new float2(0f, 1f), new float2(1f, 1f), new float2(Pad, -328f), new float2(-Pad - 4f, -310f));

        _heardLabel = RowLabel(page, "HeardLabel", AudioImportLocale.Heard, 334f);
        var heard = Strip(page, "Heard", 334f);
        _fromObject = Segment(heard, "FromObject", AudioImportLocale.FromObject, 0, () => SetSpatial(true));
        _everywhere = Segment(heard, "Everywhere", AudioImportLocale.Everywhere, 1, () => SetSpatial(false));

        _kindLabel = RowLabel(page, "KindLabel", AudioImportLocale.CountsAs, 378f);
        var kind = Strip(page, "Kind", 378f);
        _effect = Segment(kind, "Effect", AudioImportLocale.SoundEffect, 0, () => SetKind(GroupKind.Effects));
        _music = Segment(kind, "Music", AudioImportLocale.Music, 1, () => SetKind(GroupKind.Media));

        float x = Pad;
        _loop = Chip(page, "Loop", AudioImportLocale.Loop, ref x, 108f, () => Toggle(Loop));
        _arrive = Chip(page, "Arrive", AudioImportLocale.PlayOnArrival, ref x, 200f, () => Toggle(PlayOnArrival));
        _normalize = Chip(page, "Normalize", AudioImportLocale.Normalize, ref x, 164f, () => Toggle(Normalize));
        _hint = SettingsUI.Label(page, "Hint", _font, DashTheme.FontLabel, DashTheme.TextMuted, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(Pad + 4f, -480f), new float2(-Pad, -460f));

        _volumeLabel = RowLabel(page, "VolumeLabel", AudioImportLocale.Volume, 486f);
        var host = SettingsUI.Child(page, "VolumeBar", new float2(0f, 1f), new float2(1f, 1f), new float2(150f, -522f), new float2(-76f, -486f));
        host.AttachComponent<DrawBatchRoot>();
        _volume = new MediaPaneSlider(host, Clamp01(Volume.Value), DashTheme.Accent, null);
        _volume.Bind(OnVolume);
        _volumeValue = SettingsUI.Label(page, "VolumeValue", _font, DashTheme.FontBody, DashTheme.TextDim, TextHorizontalAlignment.Right,
            new float2(1f, 1f), new float2(1f, 1f), new float2(-Pad - 56f, -522f), new float2(-Pad, -486f));
    }

    private void BuildActions(Slot page)
    {
        _status = SettingsUI.Label(page, "Status", _font, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(Pad + 4f, -580f), new float2(-Pad, -532f));
        _status.WordWrap.Value = true;
        _status.Ellipsis.Value = false;

        var raw = SettingsUI.Child(page, "Raw", float2.Zero, float2.Zero, new float2(Pad, 12f), new float2(Pad + 150f, 62f));
        var rawChoice = NewChoice(raw, AsRawFile, DashTheme.RadiusControl);
        rawChoice.Text = SettingsUI.FillLabel(raw, "Text", _font, DashTheme.FontBody, DashTheme.TextDim);
        LocaleTextRegistry.Bind(rawChoice.Text, ImportLocale.AsRaw);
        Paint(rawChoice, false, true);

        var go = SettingsUI.Child(page, "Import", new float2(1f, 0f), new float2(1f, 0f), new float2(-Pad - 220f, 12f), new float2(-Pad, 62f));
        _import = NewChoice(go, RunImport, DashTheme.RadiusControl);
        _import.Text = SettingsUI.FillLabel(go, "Text", _font, DashTheme.FontHeading, DashTheme.OnAccent);
    }

    private static Slot Pin(Slot parent, string name, float top, float height)
        => SettingsUI.Child(parent, name, new float2(0f, 1f), new float2(1f, 1f), new float2(Pad, -(top + height)), new float2(-Pad, -top));

    private void SectionLabel(Slot page, string name, in LocaleText text, float top)
    {
        var label = SettingsUI.Label(page, name, _font, DashTheme.FontLabel, DashTheme.TextDim, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(Pad + 4f, -(top + 18f)), new float2(-Pad, -top));
        LocaleTextRegistry.Bind(label, in text);
    }

    private Text RowLabel(Slot page, string name, in LocaleText text, float top)
    {
        var label = SettingsUI.Label(page, name, _font, DashTheme.FontBody, DashTheme.TextDim, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(0f, 1f), new float2(Pad + 4f, -(top + 36f)), new float2(146f, -top));
        LocaleTextRegistry.Bind(label, in text);
        return label;
    }

    private static Slot Strip(Slot page, string name, float top)
    {
        var strip = SettingsUI.Child(page, name, new float2(0f, 1f), new float2(1f, 1f), new float2(150f, -(top + 36f)), new float2(-Pad, -top));
        SettingsUI.Panel(strip, MediaLook.Well, color.Transparent, DashTheme.RadiusControl + 1f);
        return strip;
    }

    private Choice Segment(Slot strip, string name, in LocaleText label, int index, Action onClick)
    {
        var slot = SettingsUI.Child(strip, name, new float2(index * 0.5f, 0f), new float2(index * 0.5f + 0.5f, 1f),
            new float2(index == 0 ? 3f : 1.5f, 3f), new float2(index == 0 ? -1.5f : -3f, -3f));
        var choice = NewChoice(slot, onClick, DashTheme.RadiusControl - 1f);
        choice.Text = SettingsUI.FillLabel(slot, "Text", _font, DashTheme.FontSmall, DashTheme.TextDim, shrinkToFit: true);
        LocaleTextRegistry.Bind(choice.Text, in label);
        return choice;
    }

    private Choice Chip(Slot page, string name, in LocaleText label, ref float x, float width, Action onClick)
    {
        var slot = SettingsUI.Child(page, name, new float2(0f, 1f), new float2(0f, 1f), new float2(x, -454f), new float2(x + width, -420f));
        x += width + 8f;
        var choice = NewChoice(slot, onClick, 17f);
        var track = SettingsUI.Child(slot, "Switch", new float2(0f, 0.5f), new float2(0f, 0.5f), new float2(10f, -7f), new float2(36f, 7f));
        choice.Track = SettingsUI.Panel(track, MediaLook.Track, MediaLook.Rim, 7f);
        choice.Knob = SwitchKnob(track);
        choice.Text = SettingsUI.Label(slot, "Text", _font, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(43f, 0f), new float2(-8f, 0f), shrinkToFit: true);
        LocaleTextRegistry.Bind(choice.Text, in label);
        return choice;
    }

    private static Slot SwitchKnob(Slot track)
    {
        var knob = SettingsUI.Child(track, "Knob", new float2(0f, 0.5f), new float2(0f, 0.5f), new float2(2f, -5f), new float2(12f, 5f));
        SettingsUI.Panel(knob, color.White, color.Transparent, 5f);
        return knob;
    }

    private Choice NewChoice(Slot slot, Action onClick, float radius)
    {
        var panel = SettingsUI.Panel(slot, DashTheme.Surface, DashTheme.Outline, radius);
        var button = slot.AttachComponent<Button>();
        button.Clicked += (_, _) => { if (CanInteract) onClick(); };
        button.AddStateTint(panel.Color, DashTheme.Surface, TintBlend.Replace);
        return new Choice { Slot = slot, Panel = panel, Button = button };
    }

    private static void Paint(Choice? choice, bool on, bool enabled, bool primary = false)
    {
        if (choice == null || choice.Button.IsDestroyed)
            return;
        color normal = primary ? DashTheme.Accent : on ? DashTheme.AccentSoft : DashTheme.Surface.WithAlpha(0.55f);
        color hover = primary ? DashTheme.AccentHover : on ? DashTheme.Accent.WithAlpha(0.28f) : DashTheme.SurfaceHover;
        color pressed = primary ? DashTheme.AccentPressed : DashTheme.Accent.WithAlpha(0.34f);
        foreach (var driver in choice.Button.StateTints)
        {
            if (driver == null || driver.IsDestroyed)
                continue;
            driver.RestColor.Value = normal;
            driver.HoverColor.Value = hover;
            driver.PushedColor.Value = pressed;
            driver.DisabledColor.Value = DashTheme.Field.WithAlpha(0.5f);
            driver.Apply();
        }
        if (choice.Button.Interactable.Value != enabled)
            choice.Button.Interactable.Value = enabled;
        var outline = on && !primary ? DashTheme.Accent : MediaLook.Rim;
        float ring = on && !primary ? 2f : DashTheme.OutlineWidth;
        if (!choice.Panel.OutlineColor.Value.Equals(outline))
            choice.Panel.OutlineColor.Value = outline;
        if (choice.Panel.OutlineThickness.Value != ring)
            choice.Panel.OutlineThickness.Value = ring;
        var text = !enabled ? DashTheme.TextMuted : primary ? DashTheme.OnAccent : on ? DashTheme.Text : DashTheme.TextDim;
        SetColor(choice.Text, text);
        SetColor(choice.Detail, enabled ? DashTheme.TextDim : DashTheme.TextMuted);
        if (choice.Mark is { IsDestroyed: false } mark)
            SettingsUI.SetTint(mark, enabled ? DashTheme.Accent : DashTheme.TextMuted);
        if (choice.Dot is { IsDestroyed: false } dot)
            SettingsUI.SetFill(dot, enabled ? DashTheme.Accent : DashTheme.TextMuted);
        if (choice.Badge != null)
        {
            var badge = enabled ? (on ? DashTheme.Accent.WithAlpha(0.3f) : DashTheme.AccentSoft) : DashTheme.Field;
            if (!choice.Badge.Color.Value.Equals(badge))
                choice.Badge.Color.Value = badge;
        }
    }

    // the picked one solid accent in a dark well, same as the video players options
    private static void PaintSegment(Choice? choice, bool on, bool enabled)
    {
        if (choice == null || choice.Button.IsDestroyed)
            return;
        Tints(choice.Button, on ? DashTheme.Accent : color.Transparent, on ? DashTheme.AccentHover : MediaLook.Hover,
            on ? DashTheme.AccentPressed : MediaLook.Hover, on ? DashTheme.Accent.WithAlpha(0.35f) : color.Transparent);
        if (choice.Button.Interactable.Value != enabled)
            choice.Button.Interactable.Value = enabled;
        SettingsUI.SetPaint(choice.Panel, choice.Panel.Color.Value, color.Transparent);
        SetColor(choice.Text, on ? color.White.WithAlpha(enabled ? 1f : 0.6f) : enabled ? MediaLook.Dim : MediaLook.Faint);
    }

    private static void PaintSwitch(Choice? choice, bool on, bool enabled)
    {
        if (choice == null || choice.Button.IsDestroyed)
            return;
        Tints(choice.Button, MediaLook.Well, DashTheme.Surface, DashTheme.SurfaceHover, MediaLook.Well);
        if (choice.Button.Interactable.Value != enabled)
            choice.Button.Interactable.Value = enabled;
        SettingsUI.SetPaint(choice.Panel, choice.Panel.Color.Value, MediaLook.Rim);
        SetColor(choice.Text, !enabled ? MediaLook.Faint : on ? DashTheme.Text : MediaLook.Dim);
        if (choice.Track is { IsDestroyed: false } track)
            SettingsUI.SetPaint(track, on ? DashTheme.Accent.WithAlpha(enabled ? 1f : 0.4f) : MediaLook.Track, on ? color.Transparent : MediaLook.Rim);
        if (choice.Knob is { IsDestroyed: false } knob)
            SettingsUI.SetOffsets(SettingsUI.Rect(knob), new float2(on ? 14f : 2f, -5f), new float2(on ? 24f : 12f, 5f));
    }

    private static void Tints(Button button, in color normal, in color hover, in color pressed, in color disabled)
    {
        foreach (var driver in button.StateTints)
        {
            if (driver == null || driver.IsDestroyed)
                continue;
            if (driver.RestColor.Value.Equals(normal) && driver.HoverColor.Value.Equals(hover)
                && driver.PushedColor.Value.Equals(pressed) && driver.DisabledColor.Value.Equals(disabled))
                continue;
            driver.RestColor.Value = normal;
            driver.HoverColor.Value = hover;
            driver.PushedColor.Value = pressed;
            driver.DisabledColor.Value = disabled;
            driver.Apply();
        }
    }

    private static void SetActive(Slot? slot, bool active)
    {
        if (slot != null && !slot.IsDestroyed && slot.ActiveSelf.Value != active)
            slot.ActiveSelf.Value = active;
    }

    private void SetForm(AudioImportForm form)
    {
        Form.Value = form;
        Repaint();
    }

    private void SetSpatial(bool on)
    {
        Spatial.Value = on;
        Repaint();
    }

    private void SetKind(GroupKind kind)
    {
        KindChosen.Value = true;
        Kind.Value = kind;
        Repaint();
    }

    private void Toggle(Sync<bool> field)
    {
        field.Value = !field.Value;
        Repaint();
    }

    [SyncMethod]
    public void OnVolume(Slider slider, float value)
    {
        if (!CanInteract)
            return;
        Volume.Value = Clamp01(value);
        RepaintVolume();
    }

    private void Step(int step)
    {
        if (_clips.Count < 2)
            return;
        StopPreview();
        _shown = ((_shown + step) % _clips.Count + _clips.Count) % _clips.Count;
        _barsLit = -1;
        Repaint();
    }

    private void Repaint()
    {
        if (_title == null || _title.IsDestroyed)
            return;
        var shown = Shown;
        bool player = Form.Value == AudioImportForm.Player;

        SetText(_title, shown != null ? LocaleText.Plain(shown.Name) : AudioImportLocale.NoSound);
        SetText(_meta, Meta(shown));
        if (_counter != null)
            SetText(_counter, $"{_shown + 1}/{_clips.Count}");
        bool canPreview = shown is { Playable: true, Remote: false } && World?.LocalUser != null;
        if (_playButton is { IsDestroyed: false } && _playButton.Interactable.Value != canPreview)
            _playButton.Interactable.Value = canPreview;
        SetActive(_playIcon?.Slot, !_previewing);
        SetActive(_stopIcon?.Slot, _previewing);
        if (_playIcon is { IsDestroyed: false })
            SettingsUI.SetTint(_playIcon, canPreview ? DashTheme.OnAccent : DashTheme.TextMuted);
        if (_stopIcon is { IsDestroyed: false })
            SettingsUI.SetTint(_stopIcon, canPreview ? DashTheme.OnAccent : DashTheme.TextMuted);
        RepaintBars(shown);

        Paint(_player, player, true);
        Paint(_orb, !player, true);
        SetText(_sectionNote, player ? LocaleText.Empty : AudioImportLocale.OrbNote);
        PaintSegment(_fromObject, Spatial.Value, player);
        PaintSegment(_everywhere, !Spatial.Value, player);
        var kind = KindShown();
        PaintSegment(_effect, kind == GroupKind.Effects, player);
        PaintSegment(_music, kind == GroupKind.Media, player);
        SetText(_kindLabel, KindChosen.Value ? AudioImportLocale.CountsAs : AudioImportLocale.CountsAsGuess);
        SetColor(_heardLabel, player ? DashTheme.TextDim : DashTheme.TextMuted);
        SetColor(_kindLabel, player ? DashTheme.TextDim : DashTheme.TextMuted);
        SetColor(_volumeLabel, player ? DashTheme.TextDim : DashTheme.TextMuted);
        PaintSwitch(_loop, Loop.Value, player);
        PaintSwitch(_arrive, PlayOnArrival.Value, player);
        PaintSwitch(_normalize, Normalize.Value, true);
        SetText(_hint, Normalize.Value
            ? AudioImportLocale.NormalizeHint
            : player ? (Spatial.Value ? AudioImportLocale.SpatialHint : AudioImportLocale.FlatHint) : LocaleText.Empty);
        _volume?.Paint(DashTheme.Accent, player);
        RepaintVolume();

        int playable = 0;
        foreach (var clip in _clips)
            if (clip.Playable || clip.ViaVideo)
                playable++;
        Paint(_import, false, playable > 0, primary: playable > 0);
        SetText(_import?.Text, playable == 0 ? AudioImportLocale.NothingToImport
            : player ? AudioImportLocale.ImportPlayers(playable) : AudioImportLocale.ImportOrbs(playable));
        SetText(_status, Status(playable));
        SetColor(_status, playable < _clips.Count ? DashTheme.Warning : DashTheme.TextDim);
    }

    private void RepaintVolume()
    {
        float t = Clamp01(Volume.Value);
        SetText(_volumeValue, $"{MathF.Round(t * 100f)}%");
        SetColor(_volumeValue, Form.Value == AudioImportForm.Player ? DashTheme.TextDim : DashTheme.TextMuted);
        if (_previewOutput is { IsDestroyed: false })
            _previewOutput.Volume.Value = t * t;
    }

    private GroupKind? KindShown()
    {
        if (KindChosen.Value)
            return Kind.Value;
        GroupKind? guess = null;
        foreach (var clip in _clips)
        {
            if (!clip.Playable || !clip.Read)
                continue;
            if (guess != null && guess != clip.Guess)
                return null;
            guess = clip.Guess;
        }
        return guess;
    }

    private void RepaintBars(ClipInfo? shown)
    {
        var bars = shown?.Bars;
        LocaleText note = shown == null ? LocaleText.Empty
            : shown.Remote ? AudioImportLocale.RemoteNote
            : shown.ViaVideo ? AudioImportLocale.ViaVideoNote(Format(shown))
            : !shown.Playable ? AudioImportLocale.CantPlayNote(Format(shown))
            : shown.Problem is { } problem ? problem
            : !shown.Read ? AudioImportLocale.ReadingNote
            : bars == null ? AudioImportLocale.TooLongNote
            : LocaleText.Empty;
        SetText(_waveNote, note);

        int lit = bars == null ? -2 : PlayedBars(shown!);
        if (lit == _barsLit)
            return;
        bool shape = _barsLit == -1 || lit == -2;
        _barsLit = lit;
        for (int i = 0; i < _bars.Count; i++)
        {
            var bar = _bars[i];
            if (bar == null || bar.IsDestroyed)
                continue;
            if (shape && bar.Slot.GetComponent<RectTransform>() is { } rect)
            {
                float h = bars != null && i < bars.Length ? bars[i] : 0f;
                SettingsUI.SetAnchors(rect, new float2(i / (float)BarCount, 0.5f - h * 0.5f), new float2((i + 1) / (float)BarCount, 0.5f + h * 0.5f));
            }
            var tint = bars == null ? color.Transparent : i < lit ? BarPlayed : BarRest;
            if (!bar.Color.Value.Equals(tint))
                bar.Color.Value = tint;
        }
    }

    private int PlayedBars(ClipInfo shown)
    {
        if (!_previewing || _previewIndex != _shown || shown.Duration <= 0.0 || World == null)
            return 0;
        double elapsed = World.Time.TotalTime - _previewStart;
        double at = Loop.Value ? elapsed % shown.Duration : System.Math.Min(elapsed, shown.Duration);
        return (int)System.Math.Round(at / shown.Duration * BarCount);
    }

    private ClipInfo? Shown => _clips.Count == 0 ? null : _clips[System.Math.Clamp(_shown, 0, _clips.Count - 1)];

    // one line per shape of facts, a list joined from pieces would come out in the builder's words
    private static LocaleText Meta(ClipInfo? clip)
    {
        if (clip == null)
            return LocaleText.Empty;
        var format = Format(clip);
        if (clip.Remote)
            return AudioImportLocale.MetaLink(format);
        float megabytes = clip.Bytes / (1024f * 1024f);
        if (clip.Read && clip.Duration > 0.0 && clip.Channels > 0 && clip.SampleRate > 0)
        {
            float kHz = MathF.Round(clip.SampleRate / 100f) / 10f;
            if (float.IsFinite(clip.PeakDb))
                return AudioImportLocale.MetaPeak(Time(clip.Duration), clip.Channels, kHz, format, clip.PeakDb);
            if (clip.Bytes > 0)
                return AudioImportLocale.MetaSize(Time(clip.Duration), clip.Channels, kHz, format, megabytes);
        }
        return clip.Bytes > 0 ? AudioImportLocale.MetaFileSize(format, megabytes) : format;
    }

    private LocaleText Status(int playable)
    {
        int count = _clips.Count;
        if (count == 0)
            return LocaleText.Empty;
        if (playable == 0)
            return count == 1 ? AudioImportLocale.NonePlayableOne(Format(_clips[0])) : AudioImportLocale.NonePlayable;
        if (playable < count)
            return AudioImportLocale.SomePlayable(playable, count);
        int videos = 0;
        foreach (var clip in _clips)
            if (clip.ViaVideo)
                videos++;
        if (videos > 0)
            return videos == count ? AudioImportLocale.ViaVideoAll : AudioImportLocale.ViaVideoSome(videos, count);
        return count > 1 ? AudioImportLocale.Several(count) : LocaleText.Empty;
    }

    private static LocaleText Format(ClipInfo clip)
        => string.IsNullOrEmpty(clip.Extension) ? AudioImportLocale.Audio : LocaleText.Plain(clip.Extension.TrimStart('.').ToUpperInvariant());

    private static string Time(double seconds)
    {
        int whole = (int)seconds;
        return whole >= 60 ? $"{whole / 60}:{whole % 60:00}" : $"0:{seconds:00.0}";
    }

    private void StartReading()
    {
        if (_reading || _clips.Count == 0 || !CanInteract)
            return;
        _reading = true;
        var clips = _clips.ToArray();
        StartTask(async () =>
        {
            await WorldContext.ToBackground();
            foreach (var clip in clips)
                Read(clip);
            await WorldContext.ToWorld();
            if (IsDestroyed)
                return;
            _barsLit = -1;
            Repaint();
            LoadPreview();
        });
    }

    // off the world thread, samples dropped once counted
    private static void Read(ClipInfo clip)
    {
        if (clip.Remote || !clip.Playable)
        {
            clip.Read = true;
            return;
        }
        try
        {
            var info = new FileInfo(clip.Source);
            clip.Bytes = info.Exists ? info.Length : 0;
            if (!info.Exists)
            {
                clip.Problem = AudioImportLocale.Gone;
                clip.Playable = false;
                return;
            }

            ClipProbe? probe;
            string? error;
            using (var stream = Open(clip.Source))
                AudioDecoders.TryProbe(stream, clip.Extension, out probe, out error);
            if (probe != null && AudioDecoders.Refusal(probe) is { } refusal)
            {
                clip.Problem = AudioImportLocale.CantPlay(refusal);
                clip.Playable = false;
                clip.ViaVideo = ImportHandlers.Video != null;
                return;
            }
            if (probe != null)
            {
                clip.Duration = probe.Duration;
                clip.Channels = probe.Channels;
                clip.SampleRate = probe.SampleRate;
                if (probe.Streams || clip.Bytes > ReadLimitBytes)
                {
                    var source = clip.Source;
                    clip.Bars = Sampled(probe.Streamed(() => Task.FromResult<Stream?>(Open(source))));
                    return;
                }
            }
            else if (clip.Bytes > ReadLimitBytes)
            {
                clip.Problem = AudioImportLocale.WontDecode(error != null ? LocaleText.Plain(error) : AudioImportLocale.UnknownFormat);
                clip.Playable = false;
                clip.ViaVideo = ImportHandlers.Video != null;
                return;
            }

            var bytes = File.ReadAllBytes(clip.Source);
            if (!AudioDecoders.TryDecode(new ReadOnlyMemory<byte>(bytes), clip.Extension, AudioDecoders.StreamAboveSamples * 2L, out var data, out error) || data == null)
            {
                clip.Problem = AudioImportLocale.WontDecode(error != null ? LocaleText.Plain(error) : AudioImportLocale.UnknownFormat);
                clip.Playable = false;
                clip.ViaVideo = ImportHandlers.Video != null;
                return;
            }
            clip.Duration = data.Duration;
            clip.Channels = data.Channels;
            clip.SampleRate = data.SampleRate;
            clip.Bars = Shape(data, out float peak);
            clip.PeakDb = peak > 0f ? 20f * MathF.Log10(peak) : float.NegativeInfinity;
        }
        catch (Exception ex)
        {
            clip.Problem = AudioImportLocale.CantRead(ex.Message);
        }
        finally
        {
            clip.Read = true;
        }
    }

    // the user's own file, read in place, shared with anything else that has it open
    private static Stream Open(string path)
        => new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.RandomAccess);

    // long clip bars from a few short stretches through each bar not every sample, decoding an hour for 64 bars is
    // minutes of bloody work
    // no peak is claimed from it
    private static float[]? Sampled(StreamedClip clip)
    {
        using var reader = clip.OpenReader();
        if (reader == null)
            return null;
        var bars = new float[BarCount];
        var window = new float[StretchFrames * clip.Channels];
        long frames = clip.FrameCount;
        for (int b = 0; b < BarCount; b++)
        {
            float loudest = 0f;
            for (int s = 0; s < SampledStretches; s++)
            {
                long at = (long)((b + (s + 0.5) / SampledStretches) / BarCount * frames) - StretchFrames / 2;
                reader.Seek(System.Math.Clamp(at, 0, System.Math.Max(0, frames - StretchFrames)));
                int read = reader.Read(window);
                for (int i = 0; i < read * clip.Channels; i++)
                {
                    float v = MathF.Abs(window[i]);
                    if (v > loudest)
                        loudest = v;
                }
            }
            float db = loudest > 0f ? 20f * MathF.Log10(loudest) : -96f;
            bars[b] = System.Math.Clamp((db + 48f) / 48f, 0.04f, 1f);
        }
        return bars;
    }

    // loudest sample in each of BarCount stretches, as a height from a 48 dB floor to full scale so quiet passages still show
    private static float[] Shape(AudioClipData data, out float peak)
    {
        var bars = new float[BarCount];
        var samples = data.Samples;
        int channels = data.Channels;
        int frames = data.FrameCount;
        peak = 0f;
        for (int b = 0; b < BarCount; b++)
        {
            int from = (int)((long)frames * b / BarCount) * channels;
            int to = (int)((long)frames * (b + 1) / BarCount) * channels;
            float loudest = 0f;
            for (int i = from; i < to && i < samples.Length; i++)
            {
                float v = MathF.Abs(samples[i]);
                if (v > loudest)
                    loudest = v;
            }
            if (loudest > peak)
                peak = loudest;
            float db = loudest > 0f ? 20f * MathF.Log10(loudest) : -96f;
            bars[b] = System.Math.Clamp((db + 48f) / 48f, 0.04f, 1f);
        }
        return bars;
    }

    // preview is local only, never replicated or saved

    private void EnsurePreview()
    {
        if (_previewCue is { IsDestroyed: false })
            return;
        _previewSlot = Slot.AddLocalSlot("Preview");
        _previewSlot.Persistent.Value = false;
        _previewClip = _previewSlot.AttachComponent<StaticAudioClip>();
        _previewCue = _previewSlot.AttachComponent<AudioCuePlayer>();
        _previewCue.PlayOnEnable.Value = false;
        _previewCue.Clip.Target = _previewClip;
        _previewOutput = _previewSlot.AttachComponent<AudioOutput>();
        _previewOutput.Source.Target = _previewCue;
        _previewOutput.Global.Value = true;
        _previewOutput.SpatialBlend.Value = 0f;
        _previewOutput.Spatialize.Value = false;
        _previewOutput.SetupAsUI();
        RepaintVolume();
    }

    // the shown clip loads as soon as it's shown so the button plays it at once
    private void LoadPreview()
    {
        var shown = Shown;
        if (shown is not { Playable: true, Remote: false } || !CanInteract)
            return;
        EnsurePreview();
        if (_previewIndex == _shown)
            return;
        _previewIndex = _shown;
        try
        {
            _previewClip!.URL.Value = new Uri(Path.GetFullPath(shown.Source));
        }
        catch (Exception ex)
        {
            Logger.Debug($"AudioImportPanel: no preview for {shown.Source}: {ex.Message}");
        }
    }

    private void TogglePreview()
    {
        if (_previewing)
        {
            StopPreview();
            Repaint();
            return;
        }
        LoadPreview();
        if (_previewCue == null || _previewIndex != _shown || World == null)
            return;
        _previewCue.CueLoop = Loop.Value;
        _previewCue.Cue();
        _previewStart = World.Time.TotalTime;
        _previewing = true;
        _barsLit = -1;
        Repaint();
    }

    private void StopPreview()
    {
        _previewCue?.StopCue();
        _previewing = false;
        _barsLit = -1;
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        if (!_previewing)
            return;
        if (_previewCue is not { IsDestroyed: false } cue || !cue.IsCuePlaying)
        {
            _previewing = false;
            _barsLit = -1;
            Repaint();
            return;
        }
        RepaintBars(Shown);
    }

    public void RunImport()
    {
        if (!CanInteract || RefuseSpawn())
            return;
        Collect();
        var sources = new List<ClipInfo>();
        foreach (var clip in _clips)
            if (clip.Playable || clip.ViaVideo || clip.Remote && AudioDecoders.IsSupportedExtension(clip.Extension))
                sources.Add(clip);
        if (sources.Count == 0)
        {
            ShowUnsupported(AudioImportLocale.NoneSupported);
            return;
        }

        StopPreview();
        bool orb = Form.Value == AudioImportForm.Orb;
        var options = new Options(Form.Value, Spatial.Value, KindChosen.Value ? Kind.Value : null, Loop.Value,
            PlayOnArrival.Value, Normalize.Value, Clamp01(Volume.Value) * Clamp01(Volume.Value));
        Logger.Debug($"AudioImportPanel: importing {sources.Count} sound(s) as {options.Form}");

        var target = ResolveTargetWorld();
        var basePos = Slot.GlobalPosition;
        var baseRot = Slot.GlobalRotation;
        int rowSize = (int)MathF.Max(1f, MathF.Ceiling(MathF.Sqrt(sources.Count)));
        float across = orb ? 0.14f : 0.75f, down = orb ? 0.16f : 0.3f;
        int index = 0;
        foreach (var clip in sources)
        {
            var grid = ImportDispatcher.GridOffset(ref index, rowSize);
            var slot = target.AddSpawnSlot(target.RootSlot, clip.Name);
            slot.GlobalPosition = basePos + baseRot * new float3(grid.x * across, -grid.y * down, 0f);
            slot.GlobalRotation = baseRot;
            slot.GlobalScale = float3.One;
            var source = clip.Source;
            var label = Label(clip);
            if (clip.Playable)
                slot.StartTask(() => BringIn(slot, source, label, options));
            else
                slot.StartTask(() => BringInAsVideo(slot, source, options));
        }
        Slot.Destroy();
    }

    private sealed record Options(AudioImportForm Form, bool Spatial, GroupKind? Kind, bool Loop, bool PlayOnArrival, bool Normalize, float Gain);

    private static string Label(ClipInfo clip)
    {
        var name = Path.GetFileNameWithoutExtension(clip.Name);
        if (string.IsNullOrEmpty(name))
            name = clip.Name;
        return clip.Read && clip.Duration > 0.0 ? $"{name}\n{Time(clip.Duration)}" : name;
    }

    // file goes into the local store first so its ADDRESS travels and every machine fetches the bytes, a link plays
    // from where it is
    private static async Task BringIn(Slot slot, string source, string label, Options options)
    {
        Uri uri;
        if (IsRemote(source))
        {
            uri = new Uri(source);
        }
        else
        {
            await WorldContext.ToBackground();
            string? stored = null;
            var db = Engine.Current?.LocalDB;
            if (db != null && File.Exists(source))
                stored = await db.ImportLocalAssetAsync(source, LocalDB.ImportLocation.Copy);
            uri = new Uri(string.IsNullOrEmpty(stored) ? Path.GetFullPath(source) : stored);
            await WorldContext.ToWorld();
        }
        if (slot.IsDestroyed)
            return;

        StaticAudioClip? clip;
        AudioPlayer? player = null;
        if (options.Form == AudioImportForm.Orb)
        {
            AudioClipOrb.Build(slot, uri, label);
            clip = slot.GetComponent<StaticAudioClip>();
        }
        else
        {
            player = await FavouriteSpawn.FillAsync<AudioPlayer>(slot, FavouriteKind.AudioPlayer);
            // a favourite lands in a later update and the rest came back between frames - xlinka
            await WorldContext.ToWorld();
            if (slot.IsDestroyed)
                return;
            player ??= slot.AttachComponent<AudioPlayer>();
            player.SetSource(uri);
            player.SetTitle(label);
            clip = player.Provider;
            if (player.Transport is { } transport)
                transport.Loop.Value = options.Loop;
            if (player.AudioOutput.Target is { } output)
            {
                output.Spatialize.Value = options.Spatial;
                output.SpatialBlend.Value = options.Spatial ? 1f : 0f;
                output.Volume.Value = options.Gain;
            }
            if (options.Kind is { } kind)
                player.SetKind(kind);
        }

        if (options.Normalize && clip != null && clip.Edit(AudioClipEdit.NormalizePeak(NormalizePeakDb)))
        {
            for (int frame = 0; frame < 3600 && !clip.IsDestroyed && clip.IsEditing; frame++)
                await WorldContext.NextUpdate();
        }

        if (player != null && options.PlayOnArrival)
        {
            // a shared playhead started before the clip loads would already be partway in when it arrives
            for (int frame = 0; frame < 1200 && !player.IsDestroyed && player.Transport is { IsClipReady: false }; frame++)
                await WorldContext.NextUpdate();
            if (!player.IsDestroyed)
                player.Play();
        }
    }

    // the video path takes the file as is, a stored copy so every machine fetches it, played by the video decoder
    private static async Task BringInAsVideo(Slot slot, string source, Options options)
    {
        var handler = ImportHandlers.Video;
        if (handler == null || slot.IsDestroyed)
            return;
        await FavouriteSpawn.FillAsync<VideoPlayer>(slot, FavouriteKind.VideoPlayer);
        if (slot.IsDestroyed)
            return;
        await handler.ImportAsync(slot, source, new VideoImportOptions(IsRemote(source), StereoLayout.None, VideoProjection.Flat));
        await WorldContext.ToWorld();
        if (slot.IsDestroyed || slot.GetComponentInChildren<VideoPlayer>() is not { } player)
            return;
        player.Loop = options.Loop;
        if (player.AudioOutput.Target is { } output)
        {
            output.Spatialize.Value = options.Spatial;
            output.SpatialBlend.Value = options.Spatial ? 1f : 0f;
            output.Volume.Value = options.Gain;
            if (options.Kind is { } kind)
                output.MixGroup.Value = kind;
        }
        if (!options.PlayOnArrival)
            return;
        for (int frame = 0; frame < 1200 && !player.IsDestroyed && player.Provider is { IsLoadPending: true }; frame++)
            await WorldContext.NextUpdate();
        if (!player.IsDestroyed && player.Provider is { LoadFailure: null })
            player.Play();
    }

    private static bool IsRemote(string source)
        => Uri.TryCreate(source, UriKind.Absolute, out var uri) && !uri.IsFile
           && !string.Equals(uri.Scheme, "local", StringComparison.OrdinalIgnoreCase);

    private static string Extension(string source)
    {
        try
        {
            if (Uri.TryCreate(source, UriKind.Absolute, out var uri) && !uri.IsFile)
                return Path.GetExtension(uri.AbsolutePath).ToLowerInvariant();
            return Path.GetExtension(source).ToLowerInvariant();
        }
        catch (ArgumentException)
        {
            return "";
        }
    }

    private static string NameFor(string source)
    {
        if (Uri.TryCreate(source, UriKind.Absolute, out var uri) && !uri.IsFile)
        {
            var last = Path.GetFileName(uri.AbsolutePath);
            return string.IsNullOrEmpty(last) ? uri.Host : last;
        }
        var name = Path.GetFileName(source);
        return string.IsNullOrEmpty(name) ? source : name;
    }

    private static void SetText(Text? text, in LocaleText content)
    {
        if (text != null && !text.IsDestroyed)
            LocaleTextRegistry.Bind(text, in content);
    }

    private static void SetColor(Text? text, in color tint)
    {
        if (text != null && !text.IsDestroyed && !text.Color.Value.Equals(tint))
            text.Color.Value = tint;
    }

    private static float Clamp01(float value) => float.IsFinite(value) ? System.Math.Clamp(value, 0f, 1f) : 1f;
}
