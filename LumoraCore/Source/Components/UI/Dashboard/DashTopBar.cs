// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core;
using Lumora.Core.Audio;
using Lumora.Core.Components.Import;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
[UserspaceOnly]
public sealed class DashTopBar : UIComponent
{
    public const float Height = 46f;
    public const float Control = 34f;
    public const float ToolWidth = Control;
    public const float ToolHeight = Control;
    private const float Pad = 6f;
    private const float ProfileWidth = 150f;
    private const float Disc = 26f;
    private const float ToolGap = 2f;
    private const float IslandGap = 16f;
    private const float PopoverGap = 6f;
    private const float TipGap = 6f;
    private const float PopoverPad = 8f;
    private const float AccountWidth = 340f;
    // popovers hang over the dock and windows, so they draw at modal level and their own chunks one above
    // as plain shell chunks the dock plates in the same band draw over the account card -xlinka
    private const int PopoverLevel = 2;
    private const int PopoverContentLevel = 3;
    private const float VoiceStripHeight = 40f;
    private const float MoreRow = 38f;
    private const float MoreWidth = 220f;
    private const float PollInterval = 0.25f;
    private const float MeterInterval = 0.05f;
    private const float MeterWidth = 96f;
    private const float MeterShort = 44f;
    private const float MeterHeight = 10f;
    private const float MeterPad = 2f;
    private const float MeterGap = 8f;
    private const float PeakWidth = 3f;
    private const float StatusGap = 8f;
    private const float StatusWidth = 108f;
    private const float CompactDotLeft = 5f;
    private const float StatusDot = 10f;
    private const float StatusInset = 10f;
    private const float StatusWordLeft = StatusInset + StatusDot + 7f;
    private const float StatusWordRight = 18f;
    private const float StatusMenuWidth = 168f;
    private const float DiscRing = 2f;
    private const float DiscDot = 10f;

    private static readonly string[] StatusModesOffered = { StatusModes.Online, StatusModes.Away, StatusModes.Busy, StatusModes.Invisible };
    private static readonly LocaleText StatusRefused = "Dash.Status.Refused".AsLocale("Could not change your status");
    private static LocaleText StatusTip(string word) => "Dash.Status.Tip".AsLocale("Your status: {0}", word);

    private static readonly VoiceMode[] Modes = { VoiceMode.Whisper, VoiceMode.Normal, VoiceMode.Shout, VoiceMode.Broadcast };


    private static readonly LocaleText[] ModeNames =
    {
        "Dash.Voice.Whisper".AsLocale("Whisper"),
        "Dash.Voice.Normal".AsLocale("Normal"),
        "Dash.Voice.Shout".AsLocale("Shout"),
        "Dash.Voice.Broadcast".AsLocale("Broadcast"),
    };


    private sealed class BarButton
    {
        public Slot Slot = null!;
        public RoundedPanel Plate = null!;
        public Image Glyph = null!;
        public RoundedButton Button = null!;
        public bool Hovered;
        public color HoverFill = DashTheme.GlassCardHover;
        public color HoverInk = DashTheme.Text;
        // the button's own colour, glyph ink at rest. null = plain grey
        public color? Tone;
        // a live state lit the way a switch that is on is, its colour washed in behind the glyph
        public Func<bool> IsLit = () => false;
        public Func<bool> IsOpen = () => false;
        public Func<bool> IsLive = () => true;
    }

    private Dashboard? _dash;
    private DashStatusIsland? _island;
    private Slot? _profile;
    private RoundedPanel? _profilePaint;
    private Text? _profileName;
    private Text? _profileStorage;
    private ArcSegment? _storageRing;
    private Image? _profileGlyph;
    private bool _profileHovered;
    private sealed class StatusRow
    {
        public string Mode = string.Empty;
        public RoundedPanel Plate = null!;
        public Text Name = null!;
        public Slot Check = null!;
        public bool Hovered;
    }

    private PeopleOwnFace? _profileFace;
    private RoundedPanel? _profileDot;
    private BarButton? _status;
    private RoundedPanel? _statusDot;
    private Text? _statusWord;
    private Slot? _statusPopover;
    private readonly List<StatusRow> _statusRows = new();
    private bool _statusVisible;
    private bool? _statusCompact;
    private string? _statusShown;
    private string? _statusWordShown;
    private BarButton? _mic;
    private bool _micLive;
    private Slot? _micMeter;
    private RectTransform? _micLevel;
    private RectTransform? _micPeak;
    private RoundedPanel? _micTrackPanel;
    private RoundedPanel? _micFillPanel;
    private RoundedPanel? _micPeakPanel;

    private BarButton? _more;
    private BarButton? _leave;
    private Slot? _accountPopover;
    private float _accountHeight;
    private Slot? _voicePopover;
    private Slot? _morePopover;
    private AccountWidgetPreset? _account;
    private VoiceWidgetPreset? _voice;
    private readonly List<HomeWidgetPreset> _tools = new();
    private readonly List<(HomeWidgetPreset Tool, Slot Row, Text Name)> _overflow = new();
    private readonly Dictionary<HomeWidgetPreset, float> _toolCenters = new();
    private readonly HashSet<HomeWidgetPreset> _hooked = new();
    private HomeWidgetPreset? _tipFor;
    private string? _tipOwner;
    private float _laidWidth = -1f;
    private float _poll = PollInterval;
    private float _meterTimer;
    private float _level;
    private float _shownLevel = -1f;
    private float _peak;
    private float _shownPeak = -1f;
    private AudioInput? _metered;
    private bool? _signedShown;
    private string? _nameShown;
    private string? _micIconShown;
    private bool _leaveKnown;
    private bool _leaveLive;
    private int _shownTools = -1;

    public AccountWidgetPreset? Account => _account != null && !_account.IsDestroyed ? _account : null;
    public VoiceWidgetPreset? Voice => _voice != null && !_voice.IsDestroyed ? _voice : null;
    public IReadOnlyList<HomeWidgetPreset> Tools => _tools;
    public Slot? ProfileSlot => _profile;
    public Slot? MicSlot => _mic?.Slot;
    public Slot? MoreSlot => _more?.Slot;
    public Slot? LeaveSlot => _leave?.Slot;
    public Slot? StatusSlot => _status?.Slot;
    public Slot? StatusPopover => _statusPopover;
    public bool StatusOpen => Shown(_statusPopover);
    public Slot? Popover => _accountPopover;
    public Slot? VoicePopover => _voicePopover;
    public Slot? MorePopover => _morePopover;
    public bool PopoverOpen => Shown(_accountPopover);
    public bool VoiceOpen => Shown(_voicePopover);
    public bool MoreOpen => Shown(_morePopover);
    public string ProfileLabel => _profileName?.Content.Value ?? string.Empty;
    public string MicIcon => _micIconShown ?? string.Empty;
    public float MicLevel => _shownLevel < 0f ? 0f : _shownLevel;
    public bool LeaveLive => _leaveLive;
    public HomeWidgetPreset? TipFor => _tipFor;
    // tools on the bar, the rest are behind the more button
    public int ToolsShown => _shownTools < 0 ? _tools.Count : _shownTools;

    private static bool Shown(Slot? slot) => slot != null && !slot.IsDestroyed && slot.ActiveSelf.Value;

    internal void Bind(Dashboard dash, DashStatusIsland island)
    {
        _dash = dash;
        _island = island;
        var rect = RectTransform ?? Slot.GetComponent<RectTransform>() ?? Slot.AttachComponent<RectTransform>();
        rect.AnchorMin.Value = new float2(0f, 1f);
        rect.AnchorMax.Value = new float2(1f, 1f);
        rect.OffsetMin.Value = new float2(Dashboard.Outer, -(Dashboard.IslandTop + Height));
        rect.OffsetMax.Value = new float2(-Dashboard.Outer, -Dashboard.IslandTop);
        Slot.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(Slot, DashTheme.GlassChrome, DashTheme.OutlineStrong, Height * 0.5f);

        BuildProfile(dash);
        _mic = AddButton(dash, "Mic", "mic", new float2(0f, 0.5f), ToggleVoice);
        _mic.IsOpen = () => VoiceOpen;
        _mic.IsLit = () => _micLive;
        _mic.Button.HoverEntered += _ => ShowOwnTip("mic", VoiceTip(), _mic.Slot);
        _mic.Button.HoverExited += _ => HideOwnTip("mic");
        BuildMicMeter();
        BuildStatus(dash);
        Slot.ActiveChanged += OnSlotActiveChanged;

        AddTool<AvatarStudioWidgetPreset>("AvatarStudio");
        AddTool<CameraWidgetPreset>("Camera");
        AddTool<StreamAudioWidgetPreset>("StreamAudio");
        // no clipboard bridge = paste can never work, so no icon at all, not a forever greyed one
        if (ImportHandlers.Clipboard != null)
            AddTool<PasteWidgetPreset>("Paste");
        AddTool<FreeformDashWidgetPreset>("FreeformDash");
        AddTool<EditWidgetsWidgetPreset>("EditWidgets");
        AddTool<NewWorldWidgetPreset>("NewWorld");
        if (!Engine.IsMobilePlatform)
            AddTool<OpenLogsWidgetPreset>("Logs");
        AddTool<OpenDebugWidgetPreset>("Debug");

        _more = AddButton(dash, "More", "more", new float2(1f, 0.5f), ToggleMore);
        _more.IsOpen = () => MoreOpen;
        _more.Tone = ActionColour.Of(ActionColour.More);
        _more.Button.HoverEntered += _ => ShowOwnTip("more", "Dash.Bar.MoreTip".AsLocale("More tools").Resolve(), _more.Slot);
        _more.Button.HoverExited += _ => HideOwnTip("more");
        _leave = AddButton(dash, "Leave", "leave", new float2(1f, 0.5f), Leave);
        _leave.HoverFill = DashTheme.Negative.WithAlpha(0.16f);
        _leave.HoverInk = DashTheme.Negative;
        _leave.Tone = ActionColour.Destroy;
        _leave.IsLive = () => _leaveLive;
        _leave.Button.HoverEntered += _ => ShowOwnTip("leave", "Dash.Bar.LeaveTip".AsLocale("Leave this world").Resolve(), _leave.Slot);
        _leave.Button.HoverExited += _ => HideOwnTip("leave");
        BuildSharing(dash);

        var shell = Slot.Parent ?? Slot;
        _accountPopover = BuildAccountPopover(dash, shell);
        _voicePopover = BuildVoicePopover(dash, shell);
        _morePopover = BuildMorePopover(dash, shell);
        _statusPopover = BuildStatusPopover(dash, shell);
        LiftContent(_accountPopover);
        LiftContent(_voicePopover);
        LiftContent(_morePopover);
        Layout();
        RefreshProfile();
        RefreshStatus();
        RefreshMic();
        RefreshLeave();
    }

    public override void OnCommonUpdate()
    {
        base.OnCommonUpdate();
        if (_dash == null || World == null)
            return;
        if (_dash.Size.Value.x != _laidWidth || _mode is { IsDestroyed: false } mode && mode.Width != _laidMode)
            Layout();
        HookTools();
        float delta = World.Time.RawDelta;
        _meterTimer += delta;
        if (_meterTimer >= MeterInterval)
        {
            float step = _meterTimer;
            _meterTimer = 0f;
            Meter(step);
        }
        _poll += delta;
        if (_poll < PollInterval)
            return;
        _poll = 0f;
        RefreshProfile();
        RefreshStatus();
        RefreshMic();
        RefreshLeave();
        RefreshSharing();
        RefreshOverflowNames();
    }

    public override void OnDestroy()
    {
        Slot.ActiveChanged -= OnSlotActiveChanged;
        SetMetering(false);
        _profileFace?.Clear();
        base.OnDestroy();
    }

    private void OnSlotActiveChanged(Slot slot)
    {
        if (!slot.IsActive)
            SetMetering(false);
    }

    private void BuildMicMeter()
    {
        _micMeter = SettingsUI.Child(Slot, "MicMeter", new float2(0f, 0.5f), new float2(0f, 0.5f),
            float2.Zero, new float2(MeterWidth, MeterHeight));
        _micMeter.AttachComponent<DrawBatchRoot>();
        _micTrackPanel = SettingsUI.Panel(_micMeter, DashTheme.MeterTrack, DashTheme.Outline, MeterHeight * 0.5f);
        var inner = SettingsUI.Child(_micMeter, "Inner", float2.Zero, float2.One,
            new float2(MeterPad, MeterPad), new float2(-MeterPad, -MeterPad));
        var fill = SettingsUI.Child(inner, "Fill", float2.Zero, new float2(0f, 1f), float2.Zero, float2.Zero);
        _micLevel = SettingsUI.Rect(fill);
        _micFillPanel = SettingsUI.Panel(fill, DashTheme.Positive, color.Transparent, (MeterHeight - 2f * MeterPad) * 0.5f);
        var peak = SettingsUI.Child(inner, "Peak", float2.Zero, new float2(0f, 1f), float2.Zero, new float2(PeakWidth, 0f));
        _micPeak = SettingsUI.Rect(peak);
        _micPeakPanel = SettingsUI.Panel(peak, DashTheme.MeterPeak, color.Transparent, PeakWidth * 0.5f);
    }

    // BUILD

    private void BuildProfile(Dashboard dash)
    {
        _profile = SettingsUI.Child(Slot, "Profile", new float2(0f, 0.5f), new float2(0f, 0.5f),
            new float2(Pad, -Control * 0.5f), new float2(Pad + ProfileWidth, Control * 0.5f));
        _profile.AttachComponent<DrawBatchRoot>();
        _profilePaint = SettingsUI.Panel(_profile, color.Transparent, color.Transparent, Control * 0.5f);

        var disc = SettingsUI.Child(_profile, "Disc", new float2(0f, 0.5f), new float2(0f, 0.5f),
            new float2(4f, -Disc * 0.5f), new float2(4f + Disc, Disc * 0.5f));
        SettingsUI.Panel(disc, DashTheme.Field.WithAlpha(0.7f), DashTheme.OutlineStrong, Disc * 0.5f);
        var storageRing = SettingsUI.Fill(disc, "StorageUsage");
        _storageRing = storageRing.AttachComponent<ArcSegment>();
        _storageRing.InnerRadius.Value = Disc * 0.5f - 1.5f;
        _storageRing.OuterRadius.Value = Disc * 0.5f;
        _storageRing.AngleStart.Value = -90f;
        _storageRing.ArcLength.Value = 0f;
        _storageRing.OutlineThickness.Value = 0f;
        storageRing.ActiveSelf.Value = false;
        var glyphSlot = SettingsUI.Child(disc, "Glyph", float2.Zero, float2.One, new float2(5f, 5f), new float2(-5f, -5f));
        _profileGlyph = glyphSlot.AttachComponent<Image>();
        _profileGlyph.Texture.Target = dash.IconProvider("avatar");
        _profileGlyph.PreserveAspect.Value = true;
        _profileGlyph.HitTarget.Value = false;
        _profileGlyph.Tint.Value = DashTheme.GlyphInk(ActionColour.Of(ActionColour.Profile));
        // inside the storage ring around the picture
        _profileFace = new PeopleOwnFace(disc, glyphSlot, dash.FontSemibold.Target ?? dash.Font.Target, Disc, DiscRing, 11f);
        var discDot = SettingsUI.Child(disc, "Dot", new float2(1f, 0f), new float2(1f, 0f),
            new float2(-DiscDot + 1f, -1f), new float2(1f, DiscDot - 1f));
        _profileDot = SettingsUI.Panel(discDot, DashTheme.TextMuted, DashTheme.Panel, DiscDot * 0.5f);
        _profileDot.OutlineThickness.Value = 2f;
        discDot.ActiveSelf.Value = false;

        _profileName = SettingsUI.Label(_profile, "Name", dash.FontSemibold.Target ?? dash.Font.Target, DashTheme.FontSmall,
            DashTheme.Text, TextHorizontalAlignment.Left, float2.Zero, float2.One, new float2(Disc + 12f, 0f), new float2(-8f, 0f),
            shrinkToFit: true);

        _profileStorage = SettingsUI.Label(_profile, "Storage", dash.Font.Target, 11f,
            DashTheme.TextDim, TextHorizontalAlignment.Left, float2.Zero, new float2(1f, 0.42f),
            new float2(Disc + 12f, 0f), new float2(-8f, 0f), shrinkToFit: true);
        _profileStorage.Slot.ActiveSelf.Value = false;

        var button = _profile.AttachComponent<RoundedButton>();
        button.CornerRadius.Value = Control * 0.5f;
        button.Clicked += (_, _) => PressProfile();
        button.HoverEntered += _ =>
        {
            _profileHovered = true;
            PaintProfile();
            if (Account?.IsSignedIn == true)
                ShowOwnTip("account", (Account.StorageGiftLabel.Length > 0
                    ? "Dash.Bar.StorageGiftTip".AsLocale("Cloud storage: {0} · {1}", Account.StorageLabel, Account.StorageGiftLabel)
                    : "Dash.Bar.StorageTip".AsLocale("Cloud storage: {0}", Account.StorageLabel)).Resolve(), _profile);
        };
        button.HoverExited += _ => { _profileHovered = false; PaintProfile(); HideOwnTip("account"); };
    }

    private BarButton AddButton(Dashboard dash, string name, string icon, in float2 anchor, Action press)
    {
        var slot = SettingsUI.Child(Slot, name, anchor, anchor, new float2(0f, -Control * 0.5f), new float2(Control, Control * 0.5f));
        slot.AttachComponent<DrawBatchRoot>();
        var entry = new BarButton { Slot = slot };
        entry.Plate = SettingsUI.Panel(slot, color.Transparent, color.Transparent, DashTheme.RadiusControl);
        var glyphSlot = SettingsUI.Child(slot, "Glyph", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f),
            new float2(-9f, -9f), new float2(9f, 9f));
        entry.Glyph = glyphSlot.AttachComponent<Image>();
        entry.Glyph.Texture.Target = dash.IconProvider(icon);
        entry.Glyph.PreserveAspect.Value = true;
        entry.Glyph.HitTarget.Value = false;
        entry.Glyph.Tint.Value = DashTheme.TextDim;
        entry.Button = slot.AttachComponent<RoundedButton>();
        entry.Button.HitOutset.Value = ToolGap * 0.5f;
        entry.Button.Clicked += (_, _) => press();
        entry.Button.HoverEntered += _ => { entry.Hovered = true; PaintButton(entry); };
        entry.Button.HoverExited += _ => { entry.Hovered = false; PaintButton(entry); };
        return entry;
    }

    // clear at rest with the glyph in its own colour, glass on hover, its colour washed in while lit or while what it
    // opens is open. a dead button never lights
    private static void PaintButton(BarButton entry)
    {
        if (entry.Plate.IsDestroyed)
            return;
        bool open = entry.IsOpen();
        bool live = entry.IsLive();
        bool lit = live && entry.IsLit();
        var hue = entry.Tone ?? DashTheme.Accent;
        var rest = entry.Tone is { } tone ? DashTheme.GlyphInk(tone) : DashTheme.TextDim;
        var fill = !live ? color.Transparent : open ? hue.WithAlpha(0.18f) : lit ? hue.WithAlpha(entry.Hovered ? 0.28f : 0.2f)
            : entry.Hovered ? entry.HoverFill : color.Transparent;
        var ink = !live ? DashTheme.TextMuted.WithAlpha(0.5f) : open || lit ? DashTheme.GlyphInk(hue) : entry.Hovered ? entry.HoverInk : rest;
        SettingsUI.SetFill(entry.Plate, fill);
        if (!entry.Glyph.Tint.Value.Equals(ink))
            entry.Glyph.Tint.Value = ink;
    }

    private void AddTool<T>(string name) where T : HomeWidgetPreset, new()
    {
        var slot = SettingsUI.Child(Slot, name, new float2(1f, 0.5f), new float2(1f, 0.5f), float2.Zero, float2.Zero);
        slot.AttachComponent<DrawBatchRoot>();
        _tools.Add(MakeTool<T>(slot));
    }

    private static T MakeTool<T>(Slot slot) where T : HomeWidgetPreset, new()
    {
        var tool = slot.AttachComponent<T>();
        tool.IconOnly = true;
        tool.Background.Value = color.Transparent;
        tool.BorderColor.Value = color.Transparent;
        tool.CornerRadius.Value = DashTheme.RadiusControl;
        return tool;
    }

    private Slot NewPopover(Dashboard dash, Slot shell, string name)
    {
        var popover = shell.AddSlot(name);
        var rect = popover.AttachComponent<RectTransform>();
        rect.AnchorMin.Value = new float2(0f, 1f);
        rect.AnchorMax.Value = new float2(0f, 1f);
        popover.AttachComponent<DrawBatchRoot>().OverlayLevel = PopoverLevel;
        var panel = popover.AttachComponent<RoundedPanel>();
        panel.CornerRadius.Value = DashTheme.RadiusPanel;
        // solid, through glass the icons under the popover read as ghosts behind the text
        panel.Color.Value = DashTheme.Panel;
        panel.OutlineColor.Value = DashTheme.OutlineStrong;
        panel.OutlineThickness.Value = DashTheme.OutlineWidth;
        panel.Material.Target = dash.BackingMaterial!;
        // swallows presses so nothing under the popover gets one
        popover.AttachComponent<PointerElement>();
        popover.ActiveSelf.Value = false;
        return popover;
    }

    private static void LiftContent(Slot popover)
    {
        foreach (var chunk in popover.GetComponentsInChildren<DrawBatchRoot>(includeSelf: false))
            chunk.OverlayLevel = PopoverContentLevel;
    }

    // below the bar at a left edge, kept on the dash
    private void PlacePopover(Slot? popover, float left, float width, float height)
    {
        if (popover == null || popover.IsDestroyed || _dash == null)
            return;
        float canvas = _dash.Size.Value.x;
        left = MathF.Max(Dashboard.Outer, MathF.Min(left, canvas - Dashboard.Outer - width));
        float top = Dashboard.IslandTop + Height + PopoverGap;
        SettingsUI.SetOffsets(SettingsUI.Rect(popover), new float2(left, -(top + height)), new float2(left + width, -top));
    }

    private Slot BuildAccountPopover(Dashboard dash, Slot shell)
    {
        var popover = NewPopover(dash, shell, "AccountPopover");
        var card = SettingsUI.Fill(popover, "Account");
        _account = card.AttachComponent<AccountWidgetPreset>();
        _account.Background.Value = color.Transparent;
        _account.BorderColor.Value = color.Transparent;
        // built now, its quota feeds the always-visible bar before the popover ever opens
        _account.EnsureBuilt();
        _accountHeight = _account.CardHeight;
        PlacePopover(popover, Dashboard.Outer, AccountWidth, _accountHeight);
        return popover;
    }

    // voice switches live in the dropdown, the meter is always on the bar
    private Slot BuildVoicePopover(Dashboard dash, Slot shell)
    {
        var popover = NewPopover(dash, shell, "VoicePopover");
        var strip = SettingsUI.Child(popover, "Voice", float2.Zero, float2.One, new float2(PopoverPad, PopoverPad), new float2(-PopoverPad, -PopoverPad));
        _voice = strip.AttachComponent<VoiceWidgetPreset>();
        
        _voice.Quiet = false; // false enables colored buttons. For some reason this was true before...
        
        _voice.ShowMeter = false;
        _voice.MinSize.Value = new float2(VoiceWidgetPreset.ControlsWidth, 32f);
        _voice.PreferredSize.Value = new float2(VoiceWidgetPreset.ControlsWidth, VoiceStripHeight);
        _voice.Background.Value = color.Transparent;
        _voice.BorderColor.Value = color.Transparent;
        return popover;
    }

    private float VoiceWidth => VoiceWidgetPreset.ControlsWidth + PopoverPad * 2f;

    // every tool as a named row, each shown only while it doesn't fit on the bar
    private Slot BuildMorePopover(Dashboard dash, Slot shell)
    {
        var popover = NewPopover(dash, shell, "MorePopover");
        for (int i = 0; i < _tools.Count; i++)
        {
            var row = SettingsUI.Child(popover, "Row" + i, new float2(0f, 1f), new float2(1f, 1f),
                new float2(PopoverPad, -(PopoverPad + (i + 1) * MoreRow)), new float2(-PopoverPad, -(PopoverPad + i * MoreRow)));
            var host = SettingsUI.Child(row, "Tool", new float2(0f, 0.5f), new float2(0f, 0.5f), new float2(0f, -Control * 0.5f), new float2(Control, Control * 0.5f));
            host.AttachComponent<DrawBatchRoot>();
            var twin = CopyTool(_tools[i], host);
            var name = SettingsUI.Label(row, "Name", dash.Font.Target, DashTheme.FontSmall, DashTheme.Text, TextHorizontalAlignment.Left,
                float2.Zero, float2.One, new float2(Control + 10f, 0f), float2.Zero, shrinkToFit: true);
            row.ActiveSelf.Value = false;
            _overflow.Add((twin, row, name));
        }
        return popover;
    }

    // status shown to friends, dot and word, dot only on a narrow dash
    private void BuildStatus(Dashboard dash)
    {
        _status = AddButton(dash, "Status", "chevron-down", new float2(0f, 0.5f), ToggleStatus);
        _status.IsOpen = () => StatusOpen;
        _status.Button.HoverEntered += _ => ShowOwnTip("status", StatusTip(_statusWordShown ?? string.Empty).Resolve(), _status.Slot);
        _status.Button.HoverExited += _ => HideOwnTip("status");
        var chevron = SettingsUI.Rect(_status.Glyph.Slot);
        SettingsUI.SetAnchors(chevron, new float2(1f, 0.5f), new float2(1f, 0.5f));
        SettingsUI.SetOffsets(chevron, new float2(-16f, -5f), new float2(-6f, 5f));

        var dot = SettingsUI.Child(_status.Slot, "Dot", new float2(0f, 0.5f), new float2(0f, 0.5f),
            new float2(StatusInset, -StatusDot * 0.5f), new float2(StatusInset + StatusDot, StatusDot * 0.5f));
        _statusDot = SettingsUI.Panel(dot, DashTheme.TextMuted, color.Transparent, StatusDot * 0.5f);
        _statusWord = SettingsUI.Label(_status.Slot, "Word", dash.FontSemibold.Target ?? dash.Font.Target, DashTheme.FontSmall,
            DashTheme.Text, TextHorizontalAlignment.Left, float2.Zero, float2.One, new float2(StatusWordLeft, 0f), new float2(-StatusWordRight, 0f),
            shrinkToFit: true);
        _status.Slot.ActiveSelf.Value = false;
    }

    // one row per status, a press applies it
    private Slot BuildStatusPopover(Dashboard dash, Slot shell)
    {
        var popover = NewPopover(dash, shell, "StatusPopover");
        for (int i = 0; i < StatusModesOffered.Length; i++)
        {
            string mode = StatusModesOffered[i];
            var slot = SettingsUI.Child(popover, mode, new float2(0f, 1f), new float2(1f, 1f),
                new float2(PopoverPad, -(PopoverPad + (i + 1) * MoreRow)), new float2(-PopoverPad, -(PopoverPad + i * MoreRow)));
            var row = new StatusRow { Mode = mode };
            row.Plate = SettingsUI.Panel(slot, color.Transparent, color.Transparent, DashTheme.RadiusControl);
            var dot = SettingsUI.Child(slot, "Dot", new float2(0f, 0.5f), new float2(0f, 0.5f),
                new float2(StatusInset, -StatusDot * 0.5f), new float2(StatusInset + StatusDot, StatusDot * 0.5f));
            SettingsUI.Panel(dot, PeopleFormat.StatusColor(mode), color.Transparent, StatusDot * 0.5f);
            row.Name = SettingsUI.Label(slot, "Name", dash.Font.Target, DashTheme.FontSmall, DashTheme.Text, TextHorizontalAlignment.Left,
                float2.Zero, float2.One, new float2(StatusWordLeft + 2f, 0f), new float2(-28f, 0f), shrinkToFit: true);
            row.Check = SettingsUI.Child(slot, "Check", new float2(1f, 0.5f), new float2(1f, 0.5f), new float2(-24f, -7f), new float2(-10f, 7f));
            var check = row.Check.AttachComponent<Image>();
            check.Texture.Target = dash.IconProvider("check");
            check.PreserveAspect.Value = true;
            check.HitTarget.Value = false;
            check.Tint.Value = DashTheme.Accent;
            row.Check.ActiveSelf.Value = false;
            var button = slot.AttachComponent<RoundedButton>();
            button.CornerRadius.Value = DashTheme.RadiusControl;
            button.Clicked += (_, _) => PickStatus(mode);
            button.HoverEntered += _ => { row.Hovered = true; PaintStatusRow(row); };
            button.HoverExited += _ => { row.Hovered = false; PaintStatusRow(row); };
            _statusRows.Add(row);
        }
        return popover;
    }

    private static HomeWidgetPreset CopyTool(HomeWidgetPreset tool, Slot host) => tool switch
    {
        AvatarStudioWidgetPreset => MakeTool<AvatarStudioWidgetPreset>(host),
        CameraWidgetPreset => MakeTool<CameraWidgetPreset>(host),
        StreamAudioWidgetPreset => MakeTool<StreamAudioWidgetPreset>(host),
        PasteWidgetPreset => MakeTool<PasteWidgetPreset>(host),
        FreeformDashWidgetPreset => MakeTool<FreeformDashWidgetPreset>(host),
        EditWidgetsWidgetPreset => MakeTool<EditWidgetsWidgetPreset>(host),
        NewWorldWidgetPreset => MakeTool<NewWorldWidgetPreset>(host),
        OpenLogsWidgetPreset => MakeTool<OpenLogsWidgetPreset>(host),
        _ => MakeTool<OpenDebugWidgetPreset>(host),
    };

    // LAYOUT

    private void Layout() => LayoutAt(_dash?.Size.Value.x ?? 0f);

    public void LayoutAt(float canvas)
    {
        if (_dash == null || canvas <= 0f)
            return;
        _laidWidth = _dash.Size.Value.x;
        float inner = MathF.Max(1f, canvas - Dashboard.Outer * 2f);

        float step = ToolWidth + ToolGap;
        float rightMin = IslandGap * 2f + DashStatusIsland.MinWidth + (Pad + Control + ToolGap)
            + (_sharingVisible ? SharingWidth + ToolGap : 0f);

        // the tools have to stay one press away so room gets given up in order. the meter gets shorter, the status shrinks to its
        // dot, then on a phone the mode button is just its icon and the profile just its picture - xlinka
        float modeWidth = _mode is { IsDestroyed: false } ? _mode.Width : 0f;
        _laidMode = modeWidth;
        float profile = ProfileWidth;
        float meter = MeterWidth;
        bool compact = false;
        bool iconOnly = false;
        float tools = _tools.Count * step - ToolGap;
        float status = _statusVisible ? StatusGap + StatusWidth : 0f;
        float statusDot = _statusVisible ? StatusGap + Control : 0f;
        float Left() => Pad + profile + 4f + Control + MeterGap + meter + (compact ? statusDot : status);
        float Right() => rightMin + (modeWidth > 0f ? (iconOnly ? Control : modeWidth) + ModeGap : 0f);
        if (modeWidth > 0f)
        {
            if (inner - Left() - Right() < tools)
                meter = MeterShort;
            if (inner - Left() - Right() < tools)
                compact = true;
            if (inner - Left() - Right() < Control + step * 3f)
                iconOnly = true;
            if (iconOnly)
                modeWidth = Control;
            rightMin = Right();
        }
        else
        {
            // the word stays while there's room for the more button and a couple of tools, else dot only. a press still
            // opens the same rows
            compact = inner - (Pad + profile + 4f + Control + MeterGap + meter + StatusGap + StatusWidth) - rightMin < Control + step * 2f;
        }
        float missing = Control - (inner - Left() - rightMin);
        if (missing > 0f)
            profile = MathF.Max(Disc + 8f, profile - missing);
        Place(_profile, new float2(Pad, -Control * 0.5f), new float2(Pad + profile, Control * 0.5f));
        ModeButton?.SetIconOnly(iconOnly);

        float micLeft = Pad + profile + 4f;
        Place(_mic?.Slot, new float2(micLeft, -Control * 0.5f), new float2(micLeft + Control, Control * 0.5f));
        float meterLeft = micLeft + Control + MeterGap;
        Place(_micMeter, new float2(meterLeft, -MeterHeight * 0.5f), new float2(meterLeft + meter, MeterHeight * 0.5f));
        float leftEnd = meterLeft + meter;
        float statusLeft = leftEnd + StatusGap;
        ShapeStatus(compact);
        if (_statusVisible)
        {
            float statusWidth = compact ? Control : StatusWidth;
            Place(_status?.Slot, new float2(statusLeft, -Control * 0.5f), new float2(statusLeft + statusWidth, Control * 0.5f));
            leftEnd = statusLeft + statusWidth;
        }
        PlacePopover(_statusPopover, Dashboard.Outer + statusLeft, StatusMenuWidth, PopoverPad * 2f + StatusModesOffered.Length * MoreRow);

        float room = inner - leftEnd - rightMin;
        int fit = System.Math.Max(0, (int)MathF.Floor((room + ToolGap) / step));
        bool more = fit < _tools.Count;
        int shown = more ? System.Math.Max(0, (int)MathF.Floor((room - Control) / step)) : _tools.Count;
        _shownTools = shown;

        float right = Pad;
        Place(_leave?.Slot, new float2(-(right + Control), -Control * 0.5f), new float2(-right, Control * 0.5f));
        right += Control + ToolGap;
        if (modeWidth > 0f)
        {
            right += ModeGap - ToolGap;
            Place(_mode!.Slot, new float2(-(right + modeWidth), -Control * 0.5f), new float2(-right, Control * 0.5f));
            right += modeWidth + ModeGap;
        }
        SetActive(_sharing, _sharingVisible);
        if (_sharingVisible)
        {
            Place(_sharing, new float2(-(right + SharingWidth), -Control * 0.5f), new float2(-right, Control * 0.5f));
            right += SharingWidth + ToolGap;
        }
        if (_more != null)
        {
            SetActive(_more.Slot, more);
            if (more)
            {
                Place(_more.Slot, new float2(-(right + Control), -Control * 0.5f), new float2(-right, Control * 0.5f));
                right += Control + ToolGap;
            }
            else
            {
                SetOpen(_morePopover, false);
            }
        }
        _toolCenters.Clear();
        for (int i = _tools.Count - 1; i >= 0; i--)
        {
            var tool = _tools[i];
            bool onBar = i < shown;
            SetActive(tool.Slot, onBar);
            if (i < _overflow.Count)
                SetActive(_overflow[i].Row, !onBar);
            if (!onBar)
                continue;
            Place(tool.Slot, new float2(-(right + ToolWidth), -ToolHeight * 0.5f), new float2(-right, ToolHeight * 0.5f));
            _toolCenters[tool] = Dashboard.Outer + inner - right - ToolWidth * 0.5f;
            right += step;
        }
        LayOverflowRows(shown);
        float rightStart = inner - (right - ToolGap);

        float left = leftEnd + IslandGap;
        float end = rightStart - IslandGap;
        float width = MathF.Max(DashStatusIsland.MinWidth, MathF.Min(DashStatusIsland.MaxWidth, end - left));
        float center = MathF.Max(left + width * 0.5f, MathF.Min(inner * 0.5f, end - width * 0.5f));
        _island?.Place(center - inner * 0.5f, width);

        PlacePopover(_voicePopover, Dashboard.Outer + micLeft, VoiceWidth, VoiceStripHeight + PopoverPad * 2f);
    }

    private void LayOverflowRows(int shown)
    {
        int row = 0;
        for (int i = shown; i < _overflow.Count; i++, row++)
        {
            SettingsUI.SetOffsets(SettingsUI.Rect(_overflow[i].Row), new float2(PopoverPad, -(PopoverPad + (row + 1) * MoreRow)),
                new float2(-PopoverPad, -(PopoverPad + row * MoreRow)));
        }
        if (_more != null && _dash != null)
        {
            float moreRight = Dashboard.Outer + MathF.Max(1f, _dash.Size.Value.x - Dashboard.Outer * 2f) - (Pad + Control + ToolGap);
            PlacePopover(_morePopover, moreRight - MoreWidth, MoreWidth, PopoverPad * 2f + row * MoreRow);
        }
    }

    private static void Place(Slot? slot, in float2 min, in float2 max)
    {
        if (slot != null && !slot.IsDestroyed)
            SettingsUI.SetOffsets(SettingsUI.Rect(slot), min, max);
    }

    private static void SetActive(Slot? slot, bool active)
    {
        if (slot != null && !slot.IsDestroyed && slot.ActiveSelf.Value != active)
            slot.ActiveSelf.Value = active;
    }

    // POPOVERS: one at a time.

    private void SetOpen(Slot? popover, bool open)
    {
        if (open)
        {
            foreach (var other in new[] { _accountPopover, _voicePopover, _morePopover, _statusPopover })
            {
                if (!ReferenceEquals(other, popover))
                    SetActive(other, false);
            }
        }
        SetActive(popover, open);
        PaintProfile();
        if (_mic != null)
            PaintButton(_mic);
        if (_more != null)
            PaintButton(_more);
        if (_status != null)
            PaintButton(_status);
    }

    public void SetPopover(bool open)
    {
        if (open && Account?.IsSignedIn != true)
            open = false;
        SetOpen(_accountPopover, open);
    }

    public void SetVoiceOpen(bool open) => SetOpen(_voicePopover, open);

    public void SetMoreOpen(bool open) => SetOpen(_morePopover, open && _more != null && _more.Slot.ActiveSelf.Value);

    public void SetStatusOpen(bool open) => SetOpen(_statusPopover, open && _statusVisible);

    private void ToggleStatus() => SetStatusOpen(!StatusOpen);

    private void ToggleVoice() => SetVoiceOpen(!VoiceOpen);

    private void ToggleMore() => SetMoreOpen(!MoreOpen);

    // a press anywhere on the dash except the open popover or its button closes it
    internal void OnDashPress(Slot? slot)
    {
        if (PopoverOpen && !(Within(slot, _accountPopover) || Within(slot, _profile)))
            SetPopover(false);
        if (VoiceOpen && !(Within(slot, _voicePopover) || Within(slot, _mic?.Slot)))
            SetVoiceOpen(false);
        if (MoreOpen && !(Within(slot, _morePopover) || Within(slot, _more?.Slot)))
            SetMoreOpen(false);
        if (StatusOpen && !(Within(slot, _statusPopover) || Within(slot, _status?.Slot)))
            SetStatusOpen(false);
    }

    private static bool Within(Slot? slot, Slot? scope)
        => slot != null && scope != null && (ReferenceEquals(slot, scope) || slot.IsDescendantOf(scope));

    // TIPS

    // a tool's button exists once the tool builds, a frame after the bar
    private void HookTools()
    {
        if (_hooked.Count == _tools.Count)
            return;
        foreach (var tool in _tools)
        {
            if (tool.IsDestroyed || _hooked.Contains(tool))
                continue;
            var button = tool.Slot.GetComponent<Button>();
            if (button == null)
                continue;
            _hooked.Add(tool);
            button.HitOutset.Value = ToolGap * 0.5f;
            var hovered = tool;
            button.HoverEntered += _ => ShowTip(hovered);
            button.HoverExited += _ => HideTip(hovered);
        }
    }

    public void ShowTip(HomeWidgetPreset tool)
    {
        if (_dash == null || !_toolCenters.TryGetValue(tool, out float center))
            return;
        _tipFor = tool;
        _tipOwner = null;
        _dash.ShowTipBelow(tool.Tip, center, Dashboard.IslandTop + Height + TipGap);
    }

    public void HideTip(HomeWidgetPreset tool)
    {
        if (!ReferenceEquals(_tipFor, tool))
            return;
        _tipFor = null;
        _dash?.ShowTipBelow(null, 0f, 0f);
    }

    private void ShowOwnTip(string owner, string text, Slot slot)
    {
        if (_dash == null)
            return;
        var rect = slot.GetComponent<RectTransform>()?.ArrangedRect;
        if (rect == null)
            return;
        float center = rect.Value.x + rect.Value.width * 0.5f + _dash.Size.Value.x * 0.5f;
        _tipFor = null;
        _tipOwner = owner;
        _dash.ShowTipBelow(text, center, Dashboard.IslandTop + Height + TipGap);
    }

    private void HideOwnTip(string owner)
    {
        if (_tipOwner != owner)
            return;
        _tipOwner = null;
        _dash?.ShowTipBelow(null, 0f, 0f);
    }

    private void RefreshOverflowNames()
    {
        foreach (var (tool, row, name) in _overflow)
        {
            if (row.ActiveSelf.Value && !name.IsDestroyed)
                ListingStyle.SetText(name, tool.Tip);
        }
    }

    // PROFILE

    private void PressProfile()
    {
        var account = Account;
        if (account == null)
            return;
        if (!account.IsSignedIn)
        {
            SetPopover(false);
            if (_dash?.DeskScreen is HomeScreen home)
                home.OpenSignIn();
            else
                account.OpenSignInDialog();
            return;
        }
        SetPopover(!PopoverOpen);
    }

    private void RefreshProfile()
    {
        var account = Account;
        bool signedIn = account?.IsSignedIn == true;
        if (signedIn)
            account!.PollStorage();
        else
            HideOwnTip("account");
        RefreshStorage(account, signedIn);
        _profileFace?.Refresh(account?.ProfileName ?? string.Empty);
        // the card grows a row when there's group storage to show
        if (account != null && account.CardHeight != _accountHeight)
        {
            _accountHeight = account.CardHeight;
            PlacePopover(_accountPopover, Dashboard.Outer, AccountWidth, _accountHeight);
        }
        if (!signedIn && PopoverOpen)
            SetPopover(false);
        string name = !signedIn ? "Dash.Bar.SignIn".AsLocale("Sign in").Resolve()
            : string.IsNullOrEmpty(account!.ProfileName) ? "Dash.Bar.Account".AsLocale("Account").Resolve() : account.ProfileName;
        if (_signedShown == signedIn && string.Equals(_nameShown, name, StringComparison.Ordinal))
            return;
        _signedShown = signedIn;
        _nameShown = name;
        if (_profileName != null && !_profileName.IsDestroyed)
        {
            SettingsUI.SetAnchors(SettingsUI.Rect(_profileName.Slot), new float2(0f, signedIn ? 0.42f : 0f), float2.One);
            ListingStyle.SetText(_profileName, name);
            ListingStyle.SetTextColor(_profileName, signedIn ? DashTheme.Text : DashTheme.TextDim);
        }
        PaintProfile();
    }

    private void RefreshStorage(AccountWidgetPreset? account, bool signedIn)
    {
        if (_profileStorage == null || _storageRing == null)
            return;
        SetActive(_profileStorage.Slot, signedIn);
        bool known = signedIn && account?.HasStorageUsage == true;
        SetActive(_storageRing.Slot, known);
        if (!signedIn || account == null)
            return;
        float fraction = account.StorageFraction;
        var tint = fraction >= 1f ? DashTheme.Negative : fraction >= 0.85f ? DashTheme.Warning : DashTheme.Accent;
        ListingStyle.SetText(_profileStorage, account.StorageLabel);
        ListingStyle.SetTextColor(_profileStorage, known && fraction >= 0.85f ? tint : DashTheme.TextDim);
        float arc = 360f * fraction;
        if (_storageRing.ArcLength.Value != arc)
            _storageRing.ArcLength.Value = arc;
        if (!_storageRing.Tint.Value.Equals(tint))
            _storageRing.Tint.Value = tint;
    }

    private void PaintProfile()
    {
        if (_profilePaint == null || _profilePaint.IsDestroyed)
            return;
        var fill = PopoverOpen ? DashTheme.AccentSoft : _profileHovered ? DashTheme.GlassCardHover : color.Transparent;
        SettingsUI.SetFill(_profilePaint, fill);
    }

    // STATUS

    private void RefreshStatus()
    {
        var social = Engine.Current?.Social;
        string? mode = social?.SelfId != null ? social.OwnStatusMode : null;
        bool visible = mode != null;
        if (visible != _statusVisible)
        {
            _statusVisible = visible;
            SetActive(_status?.Slot, visible);
            SetActive(_profileDot?.Slot, visible);
            if (!visible)
            {
                HideOwnTip("status");
                SetStatusOpen(false);
            }
            Layout();
        }
        if (mode == null)
        {
            _statusShown = null;
            return;
        }

        string word = PeopleFormat.StatusLabel(mode);
        if (mode == _statusShown && word == _statusWordShown)
            return;
        _statusShown = mode;
        _statusWordShown = word;
        var tint = PeopleFormat.StatusColor(mode);
        if (_statusDot != null)
            SettingsUI.SetFill(_statusDot, tint);
        if (_profileDot != null)
            SettingsUI.SetFill(_profileDot, tint);
        if (_statusWord != null && !_statusWord.IsDestroyed)
            ListingStyle.SetText(_statusWord, word);
        foreach (var row in _statusRows)
        {
            ListingStyle.SetText(row.Name, PeopleFormat.StatusLabel(row.Mode));
            PaintStatusRow(row);
        }
    }

    private void PaintStatusRow(StatusRow row)
    {
        if (row.Plate.IsDestroyed)
            return;
        bool on = row.Mode == _statusShown;
        SettingsUI.SetFill(row.Plate, on ? DashTheme.AccentSoft : row.Hovered ? DashTheme.GlassCardHover : color.Transparent);
        SetActive(row.Check, on);
    }

    private void ShapeStatus(bool compact)
    {
        if (_statusCompact == compact || _status == null || _statusDot == null)
            return;
        _statusCompact = compact;
        SetActive(_statusWord?.Slot, !compact);
        // the arrow stays beside the bare dot, so it still reads as something to press
        float left = compact ? CompactDotLeft : StatusInset;
        Place(_statusDot.Slot, new float2(left, -StatusDot * 0.5f), new float2(left + StatusDot, StatusDot * 0.5f));
    }

    private async void PickStatus(string mode)
    {
        SetStatusOpen(false);
        var social = Engine.Current?.Social;
        if (social == null)
            return;
        var world = World;
        var answer = social.SetOwnStatusModeAsync(mode);
        RefreshStatus();
        if ((await answer).Success)
            return;
        world?.RunInUpdates(0, () =>
        {
            if (IsDestroyed)
                return;
            RefreshStatus();
            if (_status != null)
                ShowOwnTip("status", StatusRefused.Resolve(), _status.Slot);
            world.RunInSeconds(4f, () => HideOwnTip("status"));
        });
    }

    // MICROPHONE

    private string VoiceTip()
    {
        var user = World?.LocalUser;
        if (EngineSettings.MicrophoneMuted || user == null || user.ActiveVoiceMode == VoiceMode.Mute)
            return "Dash.Voice.Muted".AsLocale("Voice: muted").Resolve();
        int index = Array.IndexOf(Modes, user.ActiveVoiceMode);
        var mode = ModeNames[index < 0 ? 1 : index];
        return (EngineSettings.MicMode == MicMode.PushToTalk
            ? "Dash.Voice.TipPushToTalk".AsLocale("Voice: {0}, {1}", mode, PushToTalkTip)
            : "Dash.Voice.Tip".AsLocale("Voice: {0}", mode)).Resolve();
    }

    private static readonly LocaleText PushToTalkTip = "Dash.Voice.PushToTalk".AsLocale("hold Push to Talk to send");

    private void RefreshMic()
    {
        if (_mic == null || _dash == null)
            return;
        var user = World?.LocalUser;
        bool muted = EngineSettings.MicrophoneMuted || user == null || user.ActiveVoiceMode == VoiceMode.Mute;
        // live is on air, green washed in behind a green mic and the only green on the bar. muted is red with the slashed
        // glyph and nothing lit -xlinka
        _micLive = !muted;


        // Try to grab the actual voice mode, instead of just using the 'muted' flag
        var mode = user!.ActiveVoiceMode;

        // Load colors from DashTheme, not from local variables
        _mic.Tone = DashTheme.VoiceColors[(int)mode];


        string icon = DashTheme.VoiceMuteIcon;
        if (!muted)
        {
            int index = Array.IndexOf(Modes, user!.ActiveVoiceMode);
            icon = DashTheme.VoiceIcons[(index < 0 ? 1 : index) + 1];
        }
        if (icon != _micIconShown)
        {
            _micIconShown = icon;
            var provider = _dash.IconProvider(icon);
            if (!ReferenceEquals(_mic.Glyph.Texture.Target, provider))
                _mic.Glyph.Texture.Target = provider;
        }
        PaintButton(_mic);
    }

    // capture device only runs while subscribed so the bar holds its own subscription while dash is up and mic on
    // muted = nothing held open
    private void Meter(float step)
    {
        var user = World?.LocalUser;

        var mode = user?.ActiveVoiceMode ?? VoiceMode.Mute;
        bool muted = EngineSettings.MicrophoneMuted || mode == VoiceMode.Mute;

        var color = DashTheme.VoiceColors[(int)mode];
        if (_micTrackPanel != null) _micTrackPanel.Color.Value = color * 0.4f;
        if (_micFillPanel != null) _micFillPanel.Color.Value = color;
        if (_micPeakPanel != null) _micPeakPanel.Color.Value = color * 2.0f;


        SetMetering(Slot.IsActive && !muted);
        // push to talk let go keeps the device but sends nothing, so the bar reads nothing
        bool silent = muted || !MicTalk.Sending;
        float peak = _metered?.LastPeak ?? 0f;
        float target = silent ? 0f : MathF.Min(1f, MathF.Sqrt(MathF.Max(0f, peak)));
        _level = target >= _level ? target : MathF.Max(target, _level - 4f * step);
        _peak = silent ? 0f : MathF.Max(_level, _peak - 0.6f * step);
        if (silent)
            _level = 0f;

        if (_micLevel != null)
        {
            _micLevel.Slot.ActiveSelf.Value = !muted; // Hide when muted

            if (!_micLevel.IsDestroyed && MathF.Abs(_level - _shownLevel) > 0.01f)
            {

                _shownLevel = _level;
                _micLevel.AnchorMax.Value = new float2(_level, 1f);
            }
        }

        if (_micPeak != null)
        {
            _micPeak.Slot.ActiveSelf.Value = !muted; // Hide when muted

            if (!_micPeak.IsDestroyed && MathF.Abs(_peak - _shownPeak) > 0.01f)
            {

                _shownPeak = _peak;
                _micPeak.AnchorMin.Value = new float2(_peak, 0f);
                _micPeak.AnchorMax.Value = new float2(_peak, 1f);
                SettingsUI.SetOffsets(_micPeak, new float2(-PeakWidth * _peak, 0f),
                    new float2(PeakWidth * (1f - _peak), 0f));
            }
        }
    }

    private void SetMetering(bool on)
    {
        var wanted = on ? Engine.Current?.AudioSystem?.DefaultAudioInput : null;
        if (ReferenceEquals(wanted, _metered))
            return;
        _metered?.RemoveSubscriber();
        _metered = wanted;
        _metered?.AddSubscriber();
    }

    // SHARING
    // on the bar for as long as this machine shares a screen into a session, red so it is never missed, a press stops it

    private const float ModeGap = 8f;
    private DashModeButton? _mode;
    private float _laidMode;

    public DashModeButton? ModeButton => _mode is { IsDestroyed: false } mode ? mode : null;

    internal void ShowModeButton()
    {
        if (_dash == null || ModeButton != null)
            return;
        var slot = SettingsUI.Child(Slot, "ToSimple", new float2(1f, 0.5f), new float2(1f, 0.5f), float2.Zero, float2.Zero);
        _mode = slot.AttachComponent<DashModeButton>();
        _mode.Setup(_dash);
        Layout();
    }

    private const float SharingWidth = 104f;
    private const float SharingDot = 9f;
    private static LocaleText SharingTip(string world)
        => "Dash.Bar.SharingTip".AsLocale("You are sharing your screen into {0}. Press to stop.", world);

    private Slot? _sharing;
    private RoundedPanel? _sharingPlate;
    private bool _sharingVisible;
    private bool _sharingHovered;

    private void BuildSharing(Dashboard dash)
    {
        _sharing = SettingsUI.Child(Slot, "Sharing", new float2(1f, 0.5f), new float2(1f, 0.5f), float2.Zero, float2.Zero);
        _sharing.AttachComponent<DrawBatchRoot>();
        _sharingPlate = SettingsUI.Panel(_sharing, DashTheme.Negative.WithAlpha(0.16f), color.Transparent, Control * 0.5f);
        var dot = SettingsUI.Child(_sharing, "Dot", new float2(0f, 0.5f), new float2(0f, 0.5f),
            new float2(StatusInset, -SharingDot * 0.5f), new float2(StatusInset + SharingDot, SharingDot * 0.5f));
        SettingsUI.Panel(dot, DashTheme.Negative, color.Transparent, SharingDot * 0.5f);
        var word = SettingsUI.Label(_sharing, "Word", dash.FontSemibold.Target ?? dash.Font.Target, DashTheme.FontSmall,
            DashTheme.Negative, TextHorizontalAlignment.Left, float2.Zero, float2.One, new float2(StatusInset + SharingDot + 7f, 0f),
            new float2(-8f, 0f), shrinkToFit: true);
        LocaleTextRegistry.Bind(word, "Dash.Bar.Sharing".AsLocale("Sharing"));
        var button = _sharing.AttachComponent<RoundedButton>();
        button.CornerRadius.Value = Control * 0.5f;
        button.ActOnRelease.Value = true;
        button.Clicked += (_, _) => Casting.ScreenCastShare.Stop();
        button.HoverEntered += _ =>
        {
            _sharingHovered = true;
            PaintSharing();
            ShowOwnTip("sharing", SharingTip(Casting.ScreenCastShare.WorldName).Resolve(), _sharing);
        };
        button.HoverExited += _ =>
        {
            _sharingHovered = false;
            PaintSharing();
            HideOwnTip("sharing");
        };
        _sharing.ActiveSelf.Value = false;
    }

    private void RefreshSharing()
    {
        bool sharing = Casting.ScreenCastShare.IsSharing;
        if (sharing == _sharingVisible)
            return;
        _sharingVisible = sharing;
        if (!sharing)
            HideOwnTip("sharing");
        Layout();
    }

    private void PaintSharing()
    {
        if (_sharingPlate is { IsDestroyed: false } plate)
            SettingsUI.SetFill(plate, DashTheme.Negative.WithAlpha(_sharingHovered ? 0.28f : 0.16f));
    }

    // LEAVE

    private static World? FocusedWorld
    {
        get
        {
            var world = Engine.Current?.WorldManager?.FocusedWorld;
            return world != null && !world.IsDestroyed ? world : null;
        }
    }

    private static bool IsLocalHome(World? world)
        => world != null && !world.IsDestroyed && world.WorldName?.Value == "LocalHome";

    private void RefreshLeave()
    {
        if (_leave == null)
            return;
        var world = FocusedWorld;
        bool live = world != null && !IsLocalHome(world);
        if (_leaveKnown && live == _leaveLive)
            return;
        _leaveKnown = true;
        _leaveLive = live;
        ListingStyle.SetInteractable(_leave.Button, live);
        PaintButton(_leave);
    }

    // confirm, fallback world and focus hand-off are the Worlds screen's job
    private void Leave()
    {
        var world = FocusedWorld;
        var dash = _dash;
        if (world == null || dash == null || IsLocalHome(world))
            return;
        foreach (var screen in dash.Screens)
        {
            if (screen is WorldsScreen worlds)
            {
                worlds.CloseWorld(world);
                return;
            }
        }
    }
}
