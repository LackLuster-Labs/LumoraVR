// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Helio.UI.Listing;
using Lumora.Core.Assets;
using Lumora.Core.Components.Chat;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Networking.Session;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
public sealed class SessionScreen : WidgetScreen
{
    public const string KindNote = "sessionnote";
    public const string KindUser = "sessionuser";
    public const string KindChoice = "sessionchoice";
    public const string KindProse = "sessionprose";

    private const float HeaderHeight = 36f;
    private const int TabCount = 4;
    private const float TabWidth = 118f;
    private const float TabTrackPad = 3f;
    private const float HeaderChipWidth = 78f;
    private const float TitleMinWidth = 160f;
    private const float ScrollbarGap = 6f;
    private const float RefreshInterval = 0.25f;
    private const float FeedbackSeconds = 1.8f;
    private const float InviteWidth = 128f;

    private static float ContentLeft => SettingsMetrics.PanelInset;
    private static float ContentRight => SettingsMetrics.PanelInset + DashScrollbar.Width + ScrollbarGap;

    private sealed class Tab
    {
        public required string Name;
        public required LocaleText Label;
        public required Slot Page;
        public required SettingsChip Chip;
    }

    private readonly List<Tab> _tabs = new();
    private readonly SettingsFonts _fonts = new();
    private readonly ListingItemSource _settingsItems = new();
    private readonly ListingItemSource _userItems = new();
    private readonly Dictionary<User, (JumpBar Bar, double Until)> _jumpRefusals = new();

    private ListingStyle _style = new ListingStyle();
    private World? _world;
    private FocusManager? _focusManager;
    private bool _localeHooked;
    private float _accum;
    private string _userSignature = string.Empty;
    private bool _settingsHadConfig;
    private bool _settingsHostedForGroup;
    private bool _settingsAuthority;

    private Slot? _header;
    private Slot? _headerInner;
    private RectTransform? _tabTrack;
    private RectTransform? _chips;
    private int _headerRows;
    private Text? _worldTitle;
    private SessionHeaderChip? _modeChip;
    private SessionHeaderChip? _roleChip;
    private Slot? _previewRow;
    private Worlds.ArtBlock? _previewArt;
    private Worlds.ThumbnailCache? _previewCache;
    private Text? _previewFacts;
    private Text? _previewDescription;

    private Slot? _settingsPage;
    private ListingView? _settingsView;
    private readonly SettingsRowFit _settingsFit = new();
    private DashScrollbar? _settingsBar;
    private Slot? _usersPage;
    private ListingView? _usersView;
    private readonly SettingsRowFit _usersFit = new();
    private DashScrollbar? _usersBar;
    private Slot? _permissionsPage;
    private SessionPermissionsPanel? _permissionsPanel;
    private SessionInvitePicker? _invitePicker;
    private SettingsChip? _inviteButton;
    private int _currentTab;
    private Slot? _chatPage;
    private SessionChatPanel? _chatPanel;

    internal SessionInvitePicker? InvitePicker => _invitePicker;

    public SessionPermissionsPanel? PermissionsPanel => _permissionsPanel;

    internal SessionChatPanel? ChatPanel => _chatPanel;

    private static World? FocusedWorld => Lumora.Core.Engine.Current?.WorldManager?.FocusedWorld;

    protected override void OnShow()
    {
        base.OnShow();
        SubscribeFocus();
        // per world since focus can move while the screen is closed
        RebuildForFocusedWorld();
        World.RunInUpdates(2, RefreshScrollbars);
    }

    protected override void OnHide()
    {
        _chatPanel?.Tick(0f, false);
        base.OnHide();
    }

    public override void OnDestroy()
    {
        if (_focusManager != null)
        {
            _focusManager.OnFocusedWorldChanged -= HandleFocusedWorldChanged;
            _focusManager = null;
        }
        if (_localeHooked)
        {
            LocaleManager.Changed -= OnLocaleChanged;
            _localeHooked = false;
        }
        // unhook config Changed handlers, or a dead screen rebinds rows on every host edit
        _permissionsPanel?.Detach();
        _permissionsPanel = null;
        _chatPanel?.Detach();
        _chatPanel = null;
        _previewCache?.Clear();
        base.OnDestroy();
    }

    // no event covers all of this, guest settings via state sync, joins and leaves, remote mutes
    // visible tab rebinds on a short interval, every write underneath is equality gated
    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (!Slot.ActiveSelf.Value)
            return;

        FitHeader();
        if (_settingsView != null && _settingsPage != null && _settingsPage.ActiveSelf.Value
            && _settingsFit.Update(SettingsUI.Rect(_settingsView.Slot).ArrangedRect.width))
            _settingsView.Refresh();
        if (_usersView != null && _usersPage != null && _usersPage.ActiveSelf.Value
            && _usersFit.Update(SettingsUI.Rect(_usersView.Slot).ArrangedRect.width))
            _usersView.Refresh();
        RefreshScrollbars();
        if (_permissionsPage != null && _permissionsPage.ActiveSelf.Value)
            _permissionsPanel?.Tick(delta);
        _invitePicker?.Tick();
        _chatPanel?.Tick(delta, _chatPage != null && _chatPage.ActiveSelf.Value);

        _accum += delta;
        if (_accum < RefreshInterval)
            return;
        _accum = 0f;

        if (!ReferenceEquals(FocusedWorld, _world))
        {
            RebuildForFocusedWorld();
            return;
        }

        ApplyHeader();
        if (_settingsPage != null && _settingsPage.ActiveSelf.Value)
        {
            if (SettingsShapeChanged())
                RebuildSettings();
            else
                _settingsView?.RefreshValues();
        }
        if (_usersPage != null && _usersPage.ActiveSelf.Value)
        {
            if (BuildUserSignature() != _userSignature)
                RebuildUsers();
            else
                _usersView?.RefreshValues();
        }
    }

    private void OnLocaleChanged()
    {
        if (IsDestroyed)
            return;
        for (int i = 0; i < _tabs.Count; i++)
            ListingStyle.SetText(_tabs[i].Chip.Text, _tabs[i].Label.Resolve());
        // pill strips hold resolved strings, a language switch has to rebuild the items
        RebuildSettings();
        RebuildUsers();
        _permissionsPanel?.OnLocaleChanged();
        _chatPanel?.OnLocaleChanged();
        ApplyHeader();
        MarkDirty();
    }

    private void RebuildForFocusedWorld()
    {
        if (!ReferenceEquals(_world, FocusedWorld)) _previewCache?.Clear();
        _world = FocusedWorld;
        ApplyHeader();
        RebuildSettings();
        RebuildUsers();
        _permissionsPanel?.Bind(_world);
        _chatPanel?.Bind(_world);
        if (_invitePicker?.IsShown == true)
            _invitePicker.Show(_world);
        MarkDirty();
    }

    private void SubscribeFocus()
    {
        if (_focusManager != null)
            return;
        _focusManager = Lumora.Core.Engine.Current?.FocusManager;
        if (_focusManager != null)
            _focusManager.OnFocusedWorldChanged += HandleFocusedWorldChanged;
    }

    private void HandleFocusedWorldChanged(World oldWorld, World newWorld)
    {
        // hidden screen rebuilds next time it's shown. deferred a frame so the switch settles
        if (IsDestroyed || !Slot.ActiveSelf.Value)
            return;
        World?.RunInUpdates(1, () =>
        {
            if (IsDestroyed || !Slot.ActiveSelf.Value)
                return;
            RebuildForFocusedWorld();
        });
    }

    private static string WorldDisplayName(World world) => Management.WorldManager.DisplayName(world);

    protected override void BuildContent(UIBuilder builder)
    {
        _dashboard = Dashboard.Of(Slot);
        _fonts.Regular = _dashboard?.Font.Target;
        _fonts.Semibold = _dashboard?.FontSemibold.Target;
        _fonts.Bold = _dashboard?.FontBold.Target;
        _style = BuildStyle();
        _tabs.Clear();

        var root = builder.Current;
        var column = root.AttachComponent<VerticalLayout>();
        column.Spacing.Value = DashTheme.GapLarge;
        column.PaddingLeft.Value = DashTheme.GapLarge;
        column.PaddingRight.Value = DashTheme.GapLarge;
        column.PaddingTop.Value = DashTheme.GapLarge;
        column.PaddingBottom.Value = 0f;
        column.StretchWidth.Value = true;
        column.StretchHeight.Value = false;

        var header = root.AddSlot("Header");
        header.AttachComponent<RectTransform>();
        SetFixedHeight(header, HeaderHeight);
        var headerInner = SettingsUI.Fill(header, "Inner", ContentLeft, 0f, ContentRight, 0f);
        _header = header;
        _headerInner = headerInner;

        BuildPreview(root);

        var contentHost = root.AddSlot("Content");
        contentHost.AttachComponent<RectTransform>();
        var hostElement = contentHost.AttachComponent<LayoutElement>();
        hostElement.FlexibleWidth.Value = 1f;
        hostElement.FlexibleHeight.Value = 1f;

        var track = BuildTabTrack(headerInner);
        AddTab(track, contentHost, "Settings", SessionLocale.TabSettings, BuildSettingsPage);
        AddTab(track, contentHost, "Users", SessionLocale.TabUsers, BuildUsersPage);
        AddTab(track, contentHost, "Chat", SessionLocale.TabChat, BuildChatPage);
        AddTab(track, contentHost, "Permissions", SessionLocale.TabPermissions, BuildPermissionsPage);
        _invitePicker = new SessionInvitePicker(_fonts, icon => _dashboard?.IconProvider(icon));
        _invitePicker.Build(SettingsUI.Fill(contentHost, "InviteHost", ContentLeft, SettingsMetrics.PanelInset, SettingsMetrics.PanelInset, 0f), MarkDirty);
        _invitePicker.Closed += () => SelectTab(_currentTab);
        BuildWorldTitle(headerInner);
        LayoutHeader(1);

        if (!_localeHooked)
        {
            LocaleManager.Changed += OnLocaleChanged;
            _localeHooked = true;
        }

        SelectTab(0);
    }

    // house palette not ListingStyle defaults, theyre raw literals that skip the themes sRGB decode and come out
    // two bloody stops too bright -xlinka
    private ListingStyle BuildStyle() => new ListingStyle
    {
        Font = _fonts.Body,
        CornerRadius = DashTheme.RadiusControl,
        RowHeight = SettingsMetrics.RowHeight,
        RowSpacing = DashTheme.Gap,
        RowFill = DashTheme.Surface,
        RowBorder = DashTheme.Outline,
        RowSelectedFill = DashTheme.SurfaceHover,
        ControlFill = DashTheme.Surface,
        NeutralFill = DashTheme.Surface,
        AccentFill = DashTheme.Accent,
        WarningFill = DashTheme.Negative,
        DisabledFill = DashTheme.Field,
        Accent = DashTheme.Accent,
        TextPrimary = DashTheme.Text,
        TextDim = DashTheme.TextDim,
        TextDisabled = DashTheme.TextMuted,
        HeaderText = DashTheme.TextMuted,
    };

    // HEADER

    private static float TabsWidth => TabTrackPad * 2f + TabWidth * TabCount;
    private static float ChipsWidth => HeaderChipWidth * 2f + DashTheme.Gap;

    // tabs split the track lane evenly, so the track can be its own width or the window's
    private Slot BuildTabTrack(Slot header)
    {
        var track = SettingsUI.Child(header, "Tabs", float2.Zero, new float2(0f, 1f), float2.Zero, new float2(TabsWidth, 0f));
        SettingsUI.Panel(track, DashTheme.Field, DashTheme.Outline, DashTheme.RadiusControl + TabTrackPad);
        _tabTrack = SettingsUI.Rect(track);
        return SettingsUI.Fill(track, "Lane", TabTrackPad, TabTrackPad, TabTrackPad, TabTrackPad);
    }

    private void AddTab(Slot track, Slot contentHost, string name, LocaleText label, Action<Slot> buildPage)
    {
        int index = _tabs.Count;
        var host = SettingsUI.Child(track, name, new float2(index / (float)TabCount, 0f),
            new float2((index + 1) / (float)TabCount, 1f), float2.Zero, float2.Zero);
        var chip = SettingsChip.Build(host, _fonts.Medium, DashTheme.FontBody, DashTheme.RadiusControl);
        ListingStyle.SetText(chip.Text, label.Resolve());
        chip.Button.Clicked += (_, _) => SelectTab(index);

        var page = contentHost.AddSlot(name);
        var pageRect = page.AttachComponent<RectTransform>();
        pageRect.AnchorMin.Value = float2.Zero;
        pageRect.AnchorMax.Value = float2.One;
        pageRect.OffsetMin.Value = float2.Zero;
        pageRect.OffsetMax.Value = float2.Zero;
        page.ActiveSelf.Value = false;
        var pageLayout = page.AttachComponent<VerticalLayout>();
        pageLayout.StretchWidth.Value = true;
        pageLayout.StretchHeight.Value = false;

        _tabs.Add(new Tab { Name = name, Label = label, Page = page, Chip = chip });
        buildPage(page);
    }

    private void BuildWorldTitle(Slot header)
    {
        var chips = SettingsUI.Child(header, "Chips", new float2(1f, 0.5f), new float2(1f, 0.5f), float2.Zero, float2.Zero);
        _chips = SettingsUI.Rect(chips);
        _modeChip = SessionHeaderChip.Build(chips, "Mode", _fonts.Medium, 0f, HeaderChipWidth);
        _roleChip = SessionHeaderChip.Build(chips, "Role", _fonts.Medium, HeaderChipWidth + DashTheme.Gap, HeaderChipWidth);

        _worldTitle = SettingsUI.Label(header, "World", _fonts.Strong, DashTheme.FontHeading, DashTheme.Text,
            TextHorizontalAlignment.Right, float2.Zero, float2.One, float2.Zero, float2.Zero, shrinkToFit: true);
    }

    private void FitHeader()
    {
        if (_headerInner == null)
            return;
        float width = SettingsUI.Rect(_headerInner).ArrangedRect.width;
        if (width <= 0f)
            return;
        int rows = width >= TabsWidth + TitleMinWidth + ChipsWidth + DashTheme.GapLarge * 2f ? 1 : 2;
        if (rows != _headerRows)
            LayoutHeader(rows);
    }

    private void LayoutHeader(int rows)
    {
        _headerRows = rows;
        if (_header != null)
            SetFixedHeight(_header, rows == 1 ? HeaderHeight : HeaderHeight * 2f + DashTheme.Gap);
        float row = HeaderHeight * 0.5f;
        float chip = DashTheme.ChipHeight * 0.5f;
        var titleRect = _worldTitle?.Slot.GetComponent<RectTransform>();
        if (rows == 1)
        {
            if (_tabTrack != null)
                Place(_tabTrack, float2.Zero, new float2(0f, 1f), float2.Zero, new float2(TabsWidth, 0f));
            if (_chips != null)
                Place(_chips, new float2(1f, 0.5f), new float2(1f, 0.5f), new float2(-ChipsWidth, -chip), new float2(0f, chip));
            if (titleRect != null)
                Place(titleRect, float2.Zero, float2.One, new float2(TabsWidth + DashTheme.GapLarge, 0f),
                    new float2(-(ChipsWidth + DashTheme.GapLarge), 0f));
        }
        else
        {
            if (_tabTrack != null)
                Place(_tabTrack, float2.Zero, new float2(1f, 0f), float2.Zero, new float2(0f, HeaderHeight));
            if (_chips != null)
                Place(_chips, float2.One, float2.One, new float2(-ChipsWidth, -row - chip), new float2(0f, -row + chip));
            if (titleRect != null)
                Place(titleRect, new float2(0f, 1f), float2.One, new float2(0f, -HeaderHeight),
                    new float2(-(ChipsWidth + DashTheme.GapLarge), 0f));
        }
        var align = rows == 1 ? TextHorizontalAlignment.Right : TextHorizontalAlignment.Left;
        if (_worldTitle != null && _worldTitle.HorizontalAlignment.Value != align)
            _worldTitle.HorizontalAlignment.Value = align;
    }

    private static void Place(RectTransform rect, in float2 anchorMin, in float2 anchorMax, in float2 offsetMin, in float2 offsetMax)
    {
        SettingsUI.SetAnchors(rect, anchorMin, anchorMax);
        SettingsUI.SetOffsets(rect, offsetMin, offsetMax);
    }

    private void ApplyHeader()
    {
        ApplyPreview();
        var world = _world;
        bool live = world != null && !world.IsDestroyed;
        if (_worldTitle != null)
            ListingStyle.SetText(_worldTitle, live ? WorldDisplayName(world!) : SessionLocale.NoWorld.Resolve());
        if (_modeChip != null)
        {
            _modeChip.SetActive(live);
            if (live)
            {
                var tint = DashTheme.ModeTint(world!.Mode);
                _modeChip.Set(DashTheme.ModeLabel(world.Mode), new color(tint.r, tint.g, tint.b, 0.85f), DashTheme.OnAccent);
            }
        }
        if (_roleChip != null)
        {
            _roleChip.SetActive(live);
            if (live)
                _roleChip.Set((world!.IsAuthority ? SessionLocale.Hosting : SessionLocale.Guest).Resolve(),
                    DashTheme.Field, DashTheme.TextDim);
        }
    }

    private void BuildPreview(Slot root)
    {
        var parts = new Worlds.BrowserParts { Regular = _fonts.Body, Semibold = _fonts.Medium, Bold = _fonts.Strong };
        _previewCache = new Worlds.ThumbnailCache(this, root.AddSlot("PreviewAssets"));
        _previewRow = root.AddSlot("WorldPreview");
        _previewRow.AttachComponent<RectTransform>();
        SetFixedHeight(_previewRow, 88f);
        var row = SettingsUI.Fill(_previewRow, "Inner", ContentLeft, 0f, ContentRight, 0f);
        var image = SettingsUI.Child(row, "Image", float2.Zero, new float2(0f, 1f), float2.Zero, new float2(156f, 0f));
        _previewArt = new Worlds.ArtBlock(parts, image, DashTheme.RadiusControl, 28f, 0f);
        var invite = SettingsUI.Child(row, "Invite", new float2(1f, 1f), new float2(1f, 1f), new float2(-InviteWidth, -36f), new float2(0f, -4f));
        _inviteButton = SettingsChip.Build(invite, _fonts.Medium, DashTheme.FontBody, DashTheme.RadiusControl);
        _inviteButton.Button.Clicked += (_, _) => OpenInvites();
        var info = SettingsUI.Fill(row, "Info", 156f + DashTheme.GapLarge, 0f, InviteWidth + DashTheme.GapLarge, 0f);
        var facts = info.AddSlot("Facts");
        Worlds.BrowserParts.PinTop(facts.AttachComponent<RectTransform>(), 4f, 32f);
        _previewFacts = parts.Label(facts, string.Empty, DashTheme.FontBody, DashTheme.Text, Worlds.BrowserParts.Weight.Semibold, wrap: true);
        var description = info.AddSlot("Description");
        Worlds.BrowserParts.PinBottom(description.AttachComponent<RectTransform>(), 4f, 40f);
        _previewDescription = parts.Label(description, string.Empty, DashTheme.FontSmall, DashTheme.TextDim, Worlds.BrowserParts.Weight.Regular, wrap: true);
    }

    private void ApplyPreview()
    {
        if (_previewRow == null || _previewArt == null || _previewCache == null) return;
        var world = _world;
        bool live = world != null && !world.IsDestroyed;
        Worlds.BrowserParts.SetActive(_previewRow, live);
        if (!live) return;
        var current = world!;
        _previewCache.OfferBase64("current", current.PreviewThumbnailBase64, ApplyPreview);
        _previewArt.SetPlaceholder(current.Mode, WorldDisplayName(current));
        _previewArt.SetTexture(_previewCache.Get("current"));
        string access = current.Configuration != null ? AccessLabels.Label(current.Configuration.AccessLevel.Value).Resolve() : string.Empty;
        string users = "Session.Preview.Users".AsLocale("{0} / {1} users",
            current.GetAllUsers().Count, current.Configuration?.MaxUsers.Value ?? 16).Resolve();
        Worlds.BrowserParts.SetText(_previewFacts, string.IsNullOrEmpty(access) ? users : access + " · " + users);
        string description = current.Session?.Metadata?.Description ?? string.Empty;
        string host = current.Session?.Metadata?.HostUsername ?? string.Empty;
        Worlds.BrowserParts.SetText(_previewDescription, !string.IsNullOrWhiteSpace(description) ? description
            : !string.IsNullOrWhiteSpace(host) ? "Invite.Card.Host".AsLocale("Hosted by {0}", host).Resolve() : string.Empty);
        if (_inviteButton != null)
        {
            var right = Networking.Session.SessionInvites.RightOf(current, current.LocalUser);
            GroupBand.PaintAction(_inviteButton, InviteLocale.Invite.Resolve(), true, false, right.Allowed);
            string tip = right.Allowed ? string.Empty : InviteLocale.Bar(right.Bar).Resolve();
            if (_inviteButton.Button.Tip.Value != tip)
                _inviteButton.Button.Tip.Value = tip;
        }
    }

    // TABS

    // picker takes the page area while open, pressing a tab closes it
    public void OpenInvites()
    {
        if (_invitePicker == null)
            return;
        for (int i = 0; i < _tabs.Count; i++)
        {
            if (_tabs[i].Page != null && !_tabs[i].Page.IsDestroyed)
                _tabs[i].Page.ActiveSelf.Value = false;
        }
        _invitePicker.Show(_world);
        MarkDirty();
    }

    // a joined or left notice lands on the Users tab - xlinka
    public void ShowUsers()
    {
        _ = ContentSlot;
        int users = _tabs.FindIndex(tab => tab.Name == "Users");
        if (users >= 0)
            SelectTab(users);
    }

    private void SelectTab(int index)
    {
        _currentTab = index;
        _invitePicker?.Hide(notify: false);
        for (int i = 0; i < _tabs.Count; i++)
        {
            var tab = _tabs[i];
            bool active = i == index;
            if (tab.Page != null && !tab.Page.IsDestroyed)
                tab.Page.ActiveSelf.Value = active;
            if (active)
                tab.Chip.SetPaint(DashTheme.Accent, DashTheme.AccentHover, DashTheme.Accent, DashTheme.OnAccent);
            else
                tab.Chip.SetPaint(color.Transparent, DashTheme.SurfaceHover, color.Transparent, DashTheme.TextDim);
        }
        // a tab coming up may show a stale world, its rows were last bound when it was last visible
        _accum = RefreshInterval;
        World?.RunInUpdates(2, RefreshScrollbars);
        MarkDirty();
    }

    private void RefreshScrollbars()
    {
        _settingsBar?.Refresh();
        _usersBar?.Refresh();
        _permissionsPanel?.RefreshScrollbar();
        _chatPanel?.RefreshScrollbar();
    }

    // same geometry as the Permissions tab so rows on all three tabs line up
    private ListingView AttachListing(Slot page, string name, ListingTemplateMapper templates,
        ListingItemSource items, out DashScrollbar bar)
    {
        var host = page.AddSlot(name);
        host.AttachComponent<RectTransform>();
        var element = host.AttachComponent<LayoutElement>();
        element.FlexibleWidth.Value = 1f;
        element.FlexibleHeight.Value = 1f;

        var viewport = SettingsUI.Fill(host, "Viewport", ContentLeft, SettingsMetrics.PanelInset, ContentRight, 0f);
        var view = ListingView.Attach(viewport, _style, templates, items);
        // same as the Settings page, a drag-scroll starting on a toggle must not flip it - xlinka
        if (view.Scroll != null)
            view.Scroll.RowsActOnRelease.Value = true;
        bar = DashScrollbar.OnRightEdge(host, SettingsMetrics.PanelInset, 0f, SettingsMetrics.PanelInset);
        bar.Bind(view.Scroll, SettingsUI.Rect(viewport),
            view.ContentSlot == null ? null : SettingsUI.Rect(view.ContentSlot), MarkDirty);
        return view;
    }

    // SETTINGS PAGE

    private void BuildSettingsPage(Slot page)
    {
        _settingsPage = page;
        var labels = new SettingsLabelTemplate(_fonts) { Fit = _settingsFit };
        var templates = new ListingTemplateMapper { DefaultHeight = SettingsMetrics.RowHeight };
        templates.Map<ListingHeader>(new SettingsSectionTemplate(_fonts));
        templates.Map<ListingToggle>(new SettingsToggleTemplate(_fonts) { Fit = _settingsFit });
        templates.Map<ListingSlider>(new SettingsSliderTemplate(_fonts) { Fit = _settingsFit });
        templates.Map<ListingAction>(new SettingsActionTemplate(_fonts) { Fit = _settingsFit });
        templates.Map<ListingLabel>(labels);
        templates.Fallback(labels);
        templates.MapKind(KindChoice, new SessionChoiceTemplate(_fonts) { Fit = _settingsFit });
        templates.MapKind(KindNote, new PermNoteTemplate(_fonts) { Fit = _settingsFit });
        templates.MapKind(KindProse, new SettingsProseTemplate(_fonts) { Fit = _settingsFit });
        templates.Map<ListingTextField>(new SettingsTextFieldTemplate(_fonts) { Fit = _settingsFit });
        _settingsView = AttachListing(page, "Settings", templates, _settingsItems, out var bar);
        _settingsBar = bar;
    }

    // item set changes shape when the config reaches a guest, authority changes, or group hosting changes
    private Lumora.Core.PublishedWorldCopies.State _settingsCopyState;

    private bool SettingsShapeChanged()
    {
        var world = _world;
        if (world == null || world.IsDestroyed)
            return _settingsHadConfig;
        var config = world.Configuration;
        return (config != null) != _settingsHadConfig
            || world.IsAuthority != _settingsAuthority
            || (config != null && config.HostGroupId.Value.Length > 0) != _settingsHostedForGroup
            || Lumora.Core.PublishedWorldCopies.StateOf(world) != _settingsCopyState;
    }

    private void RebuildSettings()
    {
        if (_settingsView == null)
            return;
        _settingsItems.ClearAll();
        _settingsHadConfig = false;

        var world = _world;
        if (world == null || world.IsDestroyed)
        {
            AddSettingsNote("none", SessionLocale.NoWorld);
            return;
        }
        _settingsAuthority = world.IsAuthority;

        var config = world.Configuration;
        if (config == null)
        {
            AddSettingsNote("syncing", SessionLocale.Syncing);
            return;
        }
        _settingsHadConfig = true;
        _settingsHostedForGroup = config.HostGroupId.Value.Length > 0;

        bool host = world.IsAuthority;
        AddSettingsNote("intro", host ? SessionLocale.IntroHost : SessionLocale.IntroGuest);

        _settingsItems.AddRoot(new ListingHeader("h.world", SessionLocale.SectionWorld));
        // home is looked up by name everywhere, so it keeps its name
        if (host && world.Name != "LocalHome")
        {
            _settingsItems.AddRoot(new ListingTextField("world.name", SessionLocale.Name)
            {
                DetailText = SessionLocale.NameHint,
                Read = () => WorldDisplayName(world),
                Write = value => RenameSession(world, config, value),
                Placeholder = SessionLocale.NamePlaceholder.Resolve(),
                MaxLength = DashTextField.WorldNameLength,
            });
        }
        else
        {
            _settingsItems.AddRoot(new ListingLabel("world.name", SessionLocale.Name, () => WorldDisplayName(world)));
        }
        _settingsItems.AddRoot(new ListingLabel("world.description", SessionLocale.Description,
            () => string.IsNullOrWhiteSpace(config.Description.Value)
                ? SessionLocale.NoDescription.Resolve()
                : config.Description.Value)
        {
            Kind = KindProse,
        });
        AddSlider(world, "world.maxusers", SessionLocale.MaxUsers, default, 1f, 64f, 1f,
            () => config.MaxUsers.Value, v => config.MaxUsers.Value = (int)MathF.Round(v),
            v => ((int)MathF.Round(v)).ToString());
        AddToggle(world, "world.allowjoin", SessionLocale.AllowJoining, SessionLocale.AllowJoiningHint,
            () => config.AllowJoin.Value, v => config.AllowJoin.Value = v);

        _settingsItems.AddRoot(new ListingHeader("h.access", SessionLocale.SectionAccess));
        AddAccess(world, config);
        AddToggle(world, "access.hide", SessionLocale.HideFromLists, SessionLocale.HideFromListsHint,
            () => config.HideFromSessionLists.Value, v => config.HideFromSessionLists.Value = v);
        AddMature(world, config);

        _settingsItems.AddRoot(new ListingHeader("h.session", SessionLocale.SectionSession));
        // tick rate is the SESSION's not the machines, a guest turning it down only starves its own loop
        // host only at the authority, read only everywhere else
        AddSlider(world, "session.tickrate", SessionLocale.TickRate, SessionLocale.TickRateHint,
            WorldSettings.MinTickRate, WorldSettings.MaxTickRate, 5f,
            () => config.NetworkTickRate.Value <= 0 ? WorldSettings.DefaultTickRate : config.NetworkTickRate.Value,
            v => config.NetworkTickRate.Value = System.Math.Clamp((int)MathF.Round(v),
                WorldSettings.MinTickRate, WorldSettings.MaxTickRate),
            v => SessionLocale.Hertz((int)MathF.Round(v)).Resolve());
        AddToggle(world, "session.mobile", SessionLocale.MobileFriendly, SessionLocale.NotActive,
            () => config.MobileFriendly.Value, v => config.MobileFriendly.Value = v);
        AddToggle(world, "session.kickidle", SessionLocale.KickIdle, SessionLocale.NotActive,
            () => config.AutoKickAFK.Value, v => config.AutoKickAFK.Value = v);
        AddSlider(world, "session.idlelimit", SessionLocale.IdleLimit, SessionLocale.NotActive, 1f, 120f, 1f,
            () => config.MaxAFKMinutes.Value, v => config.MaxAFKMinutes.Value = (int)MathF.Round(v),
            v => SessionLocale.Minutes((int)MathF.Round(v)).Resolve());
        AddToggle(world, "session.cleanup", SessionLocale.CleanupAssets, SessionLocale.NotActive,
            () => config.CleanupUnusedAssets.Value, v => config.CleanupUnusedAssets.Value = v);
        AddSlider(world, "session.cleanupevery", SessionLocale.CleanupEvery, SessionLocale.NotActive, 30f, 1800f, 30f,
            () => config.AssetCleanupInterval.Value, v => config.AssetCleanupInterval.Value = v, Duration);

        _settingsItems.AddRoot(new ListingHeader("h.saving", SessionLocale.SectionSaving));
        // only the host saves over, the host and co-hosts can take a copy of the scene as it replicated
        // not-allowed shows before any press, from the lookup. SettingsShapeChanged rebuilds this when it changes
        _settingsCopyState = Lumora.Core.PublishedWorldCopies.StateOf(world);
        bool mayCopy = _settingsCopyState == Lumora.Core.PublishedWorldCopies.State.Allowed;
        var blocked = _settingsCopyState == Lumora.Core.PublishedWorldCopies.State.Refused
            ? Lumora.Core.PublishedWorldCopies.RefusedShort : Lumora.Core.PublishedWorldCopies.CheckingShort;
        if (host)
        {
            ListingAction? save = null;
            save = new ListingAction("save.changes", SessionLocale.SaveChanges)
            {
                ButtonLabel = mayCopy ? SessionLocale.SaveChangesButton : blocked,
                Interactable = mayCopy,
                Invoke = () => SaveFocusedWorld(world, save!),
            };
            _settingsItems.AddRoot(save);
        }
        else
        {
            _settingsItems.AddRoot(new ListingLabel("save.changes", SessionLocale.SaveChanges,
                () => SessionLocale.HostOnly.Resolve()));
        }
        // a copy of the whole world is the host's and co-hosts', every role below sees why - xlinka
        if (Lumora.Core.WorldSaveRights.MayCopy(world))
        {
            ListingAction? copy = null;
            copy = new ListingAction("save.copy", SessionLocale.SaveCopy)
            {
                ButtonLabel = mayCopy ? SessionLocale.SaveCopyButton : blocked,
                Interactable = mayCopy,
                Invoke = () => SaveWorldCopy(world, copy!),
            };
            _settingsItems.AddRoot(copy);
        }
        else
        {
            _settingsItems.AddRoot(new ListingLabel("save.copy", SessionLocale.SaveCopy,
                () => SessionLocale.CoHostOnly.Resolve()));
        }
        if (_settingsCopyState == Lumora.Core.PublishedWorldCopies.State.Refused)
            AddSettingsNote("save.nocopy", Lumora.Core.PublishedWorldCopies.Refused);
        if (host && !Management.WorldManager.IsLocalHome(world)
            && (string.IsNullOrEmpty(world.PublishedWorldId) || Lumora.Core.PublishedWorldLookup.Read(world.PublishedWorldId!)?.World?.CanEdit == true))
        {
            ListingAction? publish = null;
            publish = new ListingAction("save.publish", SessionLocale.Publish)
            {
                ButtonLabel = SessionLocale.PublishButton,
                Invoke = () => PublishWorld(world),
            };
            _settingsItems.AddRoot(publish);
        }
        AddSlider(world, "save.autosave", SessionLocale.Autosave, SessionLocale.NotActive, 0f, 600f, 30f,
            () => config.AutoSaveInterval.Value, v => config.AutoSaveInterval.Value = v,
            v => v <= 0f ? SessionLocale.Off.Resolve() : Duration(v));
    }

    private void AddSettingsNote(string key, LocaleText text)
        => _settingsItems.AddRoot(new ListingCustom(key, KindNote, text));

    private void AddAccess(World world, WorldSettings config)
    {
        bool forGroup = config.HostGroupId.Value.Length > 0;
        var levels = new List<World.WorldAccessLevel>(AccessLabels.Offered(forGroup));
        if (!levels.Contains(config.AccessLevel.Value))
            levels.Add(config.AccessLevel.Value);

        if (Management.WorldManager.IsLocalHome(world))
        {
            _settingsItems.AddRoot(new ListingLabel("access.level", SessionLocale.WhoCanJoin,
                () => AccessLabels.Private.Resolve()));
            AddSettingsNote("access.local", SessionLocale.LocalStaysPrivate);
            return;
        }

        if (!world.IsAuthority)
        {
            _settingsItems.AddRoot(new ListingLabel("access.level", SessionLocale.WhoCanJoin,
                () => AccessLabels.Label(config.AccessLevel.Value).Resolve()));
            return;
        }

        var options = new List<string>(levels.Count);
        for (int i = 0; i < levels.Count; i++)
            options.Add(AccessLabels.Label(levels[i]).Resolve());

        _settingsItems.AddRoot(new SessionChoiceItem("access.level", SessionLocale.WhoCanJoin)
        {
            Kind = KindChoice,
            Options = options,
            Hint = () => AccessLabels.Hint(config.AccessLevel.Value, config.HostGroupId.Value.Length > 0),
            Read = () => levels.IndexOf(config.AccessLevel.Value),
            // changing access re-advertises the session and starts/stops the LAN beacon live
            // WorldSettings.AccessLevel handler
            Write = index =>
            {
                if (index >= 0 && index < levels.Count)
                    EditConfig(world, () => config.AccessLevel.Value = levels[index]);
            },
        });
    }

    // local home stays private, nothing to mark. a published world's 18+ comes from its record
    private void AddMature(World world, WorldSettings config)
    {
        if (Management.WorldManager.IsLocalHome(world))
            return;
        if (world.IsAuthority && world.PublishedWorldMature)
        {
            _settingsItems.AddRoot(new ListingToggle("access.mature", SessionLocale.Mature)
            {
                DetailText = SessionLocale.MatureForced,
                Interactable = false,
                Read = () => true,
                Write = _ => { },
            });
            return;
        }
        AddToggle(world, "access.mature", SessionLocale.Mature, SessionLocale.MatureHint,
            () => config.Mature.Value || (!world.IsAuthority && PublishedMature(config)),
            v => config.Mature.Value = v);
    }

    // a guest has no record of its own to read, only the world the session shows
    private static bool PublishedMature(WorldSettings config)
    {
        string id = config.PublishedFrom.Value ?? string.Empty;
        return id.Length > 0 && Lumora.Core.PublishedWorldLookup.Read(id)?.World?.Mature == true;
    }

    private void AddToggle(World world, string key, LocaleText label, LocaleText hint, Func<bool> read, Action<bool> write)
    {
        if (world.IsAuthority)
        {
            _settingsItems.AddRoot(new ListingToggle(key, label)
            {
                DetailText = hint,
                Read = read,
                Write = value => EditConfig(world, () => write(value)),
            });
            return;
        }
        _settingsItems.AddRoot(new ListingLabel(key, label,
            () => (read() ? SessionLocale.On : SessionLocale.Off).Resolve()));
    }

    private void AddSlider(World world, string key, LocaleText label, LocaleText hint, float min, float max, float step,
        Func<float> read, Action<float> write, Func<float, string> format)
    {
        if (world.IsAuthority)
        {
            _settingsItems.AddRoot(new ListingSlider(key, label)
            {
                DetailText = hint,
                Min = min,
                Max = max,
                Step = step,
                Read = read,
                Write = value => EditConfig(world, () => write(value)),
                Format = format,
            });
            return;
        }
        _settingsItems.AddRoot(new ListingLabel(key, label, () => format(read())));
    }

    private static string Duration(float seconds)
    {
        int total = (int)MathF.Round(seconds);
        if (total < 60)
            return SessionLocale.Seconds(total).Resolve();
        if (total % 60 == 0)
            return SessionLocale.Minutes(total / 60).Resolve();
        return $"{SessionLocale.Minutes(total / 60).Resolve()} {SessionLocale.Seconds(total % 60).Resolve()}";
    }

    // THE SANCTIONED WRITER
    // every WorldSettings member is config locked, a write outside the worlds edit scope gets refused -xlinka
    private static void EditConfig(World world, Action apply)
    {
        if (world == null || world.IsDestroyed || !world.IsAuthority)
            return;
        using var configEdit = world.EnterConfigEdit();
        apply();
    }

    private static void RenameSession(World world, WorldSettings config, string typed)
    {
        string name = typed.Trim();
        if (name.Length > 0)
            EditConfig(world, () => config.SessionName.Value = name);
    }

    // SAVING

    // local home writes over its own file, the only save that stays on this machine. any other world goes to the
    // cloud inventory under its own name -xlinka
    private void SaveFocusedWorld(World world, ListingAction action)
    {
        if (world.Name == "LocalHome")
        {
            ShowActionResult(action, SessionLocale.SaveChangesButton,
                world.SaveToFile(Lumora.Core.Engine.LocalHomeSavePath) ? SessionLocale.Saved : SessionLocale.SaveFailed);
            return;
        }
        UploadWorld(world, world.OwnWorldName ?? WorldDisplayName(world), action, SessionLocale.SaveChangesButton, over: true);
    }

    private void SaveWorldCopy(World world, ListingAction action)
    {
        var stem = world.OwnWorldName ?? WorldDisplayName(world);
        UploadWorld(world, $"{stem} {DateTime.Now:yyyy-MM-dd HH.mm}", action, SessionLocale.SaveCopyButton);
    }

    private void PublishWorld(World world)
    {
        var dash = _dashboard;
        if (dash == null)
            return;
        foreach (var screen in dash.Screens)
        {
            if (screen is not WorldsScreen worlds)
                continue;
            dash.SwitchTo(worlds);
            worlds.OpenPublishForWorld(world);
            return;
        }
    }

    // overwrite only the signed-in owners source item
    // first saves and copies use the open inventory folder - xlinka
    private void UploadWorld(World world, string name, ListingAction action, LocaleText idle, bool over = false)
    {
        if (!Lumora.Core.Inventory.IsSignedIn)
        {
            ShowActionResult(action, idle, SessionLocale.SignInFirst);
            return;
        }
        SetActionLabel(action, SessionLocale.Uploading);
        var account = Lumora.Core.InventorySync.Account;
        string? itemId = null;
        string? notice = null;
        Lumora.Core.InventoryPlace place;
        if (over && world.SavedItemId != null && world.SavedItemAccount == account)
        {
            itemId = world.SavedItemId;
            name = world.SavedItemName ?? name;
            place = new Lumora.Core.InventoryPlace(world.SavedItemOwner, world.SavedItemFolder ?? Lumora.Core.Inventory.Root, string.Empty);
        }
        else
            place = Lumora.Core.Inventory.SavePlace(out notice);
        var task = Lumora.Core.Inventory.SaveWorldAsync(world, name, place, itemId);
        _ = task.ContinueWith(t =>
        {
            bool ok = t.Status == System.Threading.Tasks.TaskStatus.RanToCompletion && t.Result.Ok;
            var message = t.Status == System.Threading.Tasks.TaskStatus.RanToCompletion
                ? t.Result.Message
                : t.Exception?.GetBaseException().Message ?? "upload failed";
            Logging.Logger.Log($"Save world '{name}': {(notice != null ? notice + " " : string.Empty)}{message}");
            if (ok && over && itemId == null && t.Result.ItemId != null)
            {
                world.SavedItemId = t.Result.ItemId;
                world.SavedItemAccount = account;
                world.SavedItemName = name;
                world.SavedItemFolder = place.FolderId;
                world.SavedItemOwner = place.OwnerId;
            }
            bool email = t.Status == System.Threading.Tasks.TaskStatus.RanToCompletion && t.Result.Code == Lumora.Core.AccountEmail.NotVerifiedCode;
            bool refused = t.Status == System.Threading.Tasks.TaskStatus.RanToCompletion && t.Result.Code == Lumora.Core.PublishedWorldCopies.RefusedCode;
            var shown = refused ? Lumora.Core.PublishedWorldCopies.RefusedShort : email ? Lumora.Core.AccountEmailLocale.VerifyFirst : !ok ? SessionLocale.SaveFailed : notice != null ? "Session.Save.ToInventory".AsLocale("Saved to Inventory") : SessionLocale.Saved;
            World?.RunSynchronously(() => ShowActionResult(action, idle, shown));
        });
    }

    // result shows on the button for a moment, then it reverts to idle
    private void ShowActionResult(ListingAction action, LocaleText idle, LocaleText result)
    {
        if (IsDestroyed)
            return;
        SetActionLabel(action, result);
        World?.RunInSeconds(FeedbackSeconds, () =>
        {
            if (!IsDestroyed)
                SetActionLabel(action, idle);
        });
    }

    private void SetActionLabel(ListingAction action, LocaleText label)
    {
        action.ButtonLabel = label;
        _settingsView?.RefreshValues();
        MarkDirty();
    }

    // USERS PAGE

    private void BuildUsersPage(Slot page)
    {
        _usersPage = page;
        var templates = new ListingTemplateMapper { DefaultHeight = SessionUserRowTemplate.RowHeight };
        templates.Map<ListingHeader>(new SettingsSectionTemplate(_fonts));
        templates.MapKind(KindUser, new SessionUserRowTemplate(_fonts, this) { Fit = _usersFit });
        templates.MapKind(KindNote, new PermNoteTemplate(_fonts) { Fit = _usersFit });
        templates.Fallback(new SettingsLabelTemplate(_fonts) { Fit = _usersFit });
        templates.Map<ListingAction>(new SettingsActionTemplate(_fonts) { Fit = _usersFit });
        _usersView = AttachListing(page, "Users", templates, _userItems, out var bar);
        _usersBar = bar;
    }

    private void RebuildUsers()
    {
        if (_usersView == null)
            return;
        _userItems.ClearAll();
        _jumpRefusals.Clear();
        _userSignature = BuildUserSignature();

        var world = _world;
        if (world == null || world.IsDestroyed)
        {
            _userItems.AddRoot(new ListingCustom("none", KindNote, SessionLocale.NoWorld));
            return;
        }

        var users = world.GetAllUsers();
        _userItems.AddRoot(new ListingHeader("h.people",
            LocaleText.Plain($"{SessionLocale.People.Resolve()} · {users.Count}")));
        foreach (var user in users)
        {
            if (user == null || user.IsDestroyed)
                continue;
            // keyed on identity not name, a late name must not look like a new row
            string key = "user." + (string.IsNullOrEmpty(user.UserID.Value)
                ? user.ReferenceID.ToString()
                : user.UserID.Value);
            _userItems.AddRoot(new ListingCustom(key, KindUser, LocaleText.Plain(SessionPermissionsPanel.DisplayName(user)))
            {
                Tag = user,
            });
        }
        var remembered = Networking.Session.RememberedEditConsent.Entries(world.LocalUser);
        if (remembered.Count > 0)
            _userItems.AddRoot(new ListingHeader("h.remembered", EditConsentLocale.RememberedHeading));
        foreach (var person in remembered)
        {
            _userItems.AddRoot(new ListingAction("remembered." + person.AccountId, LocaleText.Plain(person.Name))
            {
                ButtonLabel = EditConsentLocale.Forget,
                Invoke = () =>
                {
                    world.RunSynchronously(() => Networking.Session.RememberedEditConsent.Forget(world.LocalUser, person.AccountId));
                    MarkDirty();
                },
            });
        }
        if (users.Count <= 1)
            _userItems.AddRoot(new ListingCustom("alone", KindNote,
                world.IsAuthority ? SessionLocale.AloneHost : SessionLocale.AloneGuest));
    }

    private string BuildUserSignature()
    {
        var world = _world;
        if (world == null || world.IsDestroyed)
            return string.Empty;
        var users = world.GetAllUsers();
        var builder = new System.Text.StringBuilder(users.Count * 12);
        for (int i = 0; i < users.Count; i++)
        {
            var user = users[i];
            if (user == null || user.IsDestroyed)
                continue;
            builder.Append(user.ReferenceID).Append(':');
        }
        foreach (var person in Networking.Session.RememberedEditConsent.Entries(world.LocalUser))
            builder.Append(person.AccountId).Append(':').Append(person.Name).Append(';');
        return builder.ToString();
    }

    // USER ROW ACTIONS
    // every action re-checks state, the row only reflects the last bind

    internal bool IsHostUser(User user)
    {
        var permissions = _world?.DataModelPermissions;
        return permissions != null && ReferenceEquals(permissions.GetRole(user), permissions.HostRole);
    }

    // the buttons this persons role allows on that person, the host checks the ask again on its own view
    internal bool CanAct(User user, ModerationAct act)
        => _world != null && !_world.IsDestroyed && !user.IsLocal
            && SessionModeration.May(_world, _world.LocalUser, user, act);

    internal bool CanModerate(User user)
        => CanAct(user, ModerationAct.Kick) || CanAct(user, ModerationAct.Ban) || CanAct(user, ModerationAct.Silence)
            || CanAct(user, ModerationAct.Respawn);

    // roles only for a role allowed to see them, your own always
    internal string DescribeUser(User user, bool hostUser)
    {
        bool sees = hostUser || user.IsLocal || SessionModeration.SeesRoles(_world, _world?.LocalUser);
        string role = hostUser ? RoleLabels.Host.Resolve()
            : sees ? RoleLabels.Of(_world?.DataModelPermissions?.GetRole(user)) : string.Empty;
        if (user.IsBot)
            role = role.Length > 0 ? PeopleLocale.ChipBot.Resolve() + " · " + role : PeopleLocale.ChipBot.Resolve();
        string tail = user.IsLocal ? SessionLocale.You.Resolve() : user.IsBlockedByMe ? SessionLocale.BlockedByYou.Resolve() : string.Empty;
        return role.Length == 0 ? tail : tail.Length == 0 ? role : $"{role} · {tail}";
    }

    // on the worlds own update, the host acts, anyone else asks the host
    private void Moderate(User user, ModerationAct act)
    {
        var world = user.World;
        if (world == null || world.IsDestroyed)
            return;
        world.RunSynchronously(() =>
        {
            if (!user.IsDestroyed)
                SessionModeration.Ask(world, user, act);
        });
    }

    internal void ToggleMuted(User user)
    {
        if (!CanAct(user, ModerationAct.Mute))
            return;
        Moderate(user, user.IsMuted.Value ? ModerationAct.Unmute : ModerationAct.Mute);
        _usersView?.RefreshValues();
    }

    internal void ToggleSilenced(User user)
    {
        if (!CanAct(user, ModerationAct.Silence))
            return;
        Moderate(user, user.IsSilenced.Value ? ModerationAct.Unsilence : ModerationAct.Silence);
        _usersView?.RefreshValues();
    }

    internal void ToggleMutedForMe(User user)
    {
        if (user.IsLocal)
            return;
        user.SetAudioLocallyBlocked(!user.IsAudioLocallyBlocked);
        _usersView?.RefreshValues();
    }

    // edit consent from the row, request or revoke. both write this machines own record in the session world
    // on its update -xlinka
    internal void AskToEdit(User user)
    {
        var world = user.World;
        if (user.IsLocal || world == null || world.IsDestroyed)
            return;
        world.RunSynchronously(() =>
        {
            if (!user.IsDestroyed)
                Networking.Session.SessionEditConsent.Ask(world, user);
        });
    }

    // the same yes a request gets, asked here instead of in the popup so a stray click can't hand it out - xlinka
    internal void LetEdit(User user)
    {
        var world = user.World;
        if (user.IsLocal || world == null || world.IsDestroyed)
            return;
        string name = SessionPermissionsPanel.DisplayName(user);
        ModalHost.Confirm(_usersPage, EditConsentLocale.PromptTitle(name),
            EditConsentLocale.LetMessage(name, EditConsentDashboardPrompter.WorldName(world)), EditConsentLocale.Allow, () =>
            {
                if (user.IsDestroyed || world.IsDestroyed)
                    return;
                world.RunSynchronously(() =>
                {
                    if (!user.IsDestroyed)
                        Networking.Session.SessionEditConsent.Grant(world, user);
                });
                _usersView?.RefreshValues();
            }, destructive: false);
    }

    internal void TakeBackEdits(User user)
    {
        var world = user.World;
        if (user.IsLocal || world == null || world.IsDestroyed)
            return;
        world.RunSynchronously(() =>
        {
            if (!user.IsDestroyed)
                Networking.Session.SessionEditConsent.Revoke(world, user);
        });
    }

    internal void RequestKick(User user)
    {
        if (!CanAct(user, ModerationAct.Kick))
            return;
        string name = SessionPermissionsPanel.DisplayName(user);
        ModalHost.Confirm(_usersPage, PermissionLocale.KickTitle, PermissionLocale.KickMessage(name),
            PermissionLocale.KickConfirm, () =>
            {
                if (user.IsDestroyed)
                    return;
                Moderate(user, ModerationAct.Kick);
                RebuildUsers();
            });
    }

    internal void RequestBan(User user)
    {
        var world = _world;
        if (world == null || !CanAct(user, ModerationAct.Ban))
            return;
        string name = SessionPermissionsPanel.DisplayName(user);
        ModalHost.Confirm(_usersPage, SessionLocale.BanTitle, SessionLocale.BanMessage(name, WorldDisplayName(world)),
            SessionLocale.Ban, () =>
            {
                if (user.IsDestroyed)
                    return;
                Moderate(user, ModerationAct.Ban);
                RebuildUsers();
            });
    }

    internal void Respawn(User user)
    {
        var world = user.World;
        if (world == null || world.IsDestroyed)
            return;
        if (!user.IsLocal)
        {
            if (CanAct(user, ModerationAct.Respawn))
                Moderate(user, ModerationAct.Respawn);
            return;
        }
        world.RunSynchronously(() =>
        {
            if (!user.IsDestroyed)
                world.RequestLocalRespawn();
        });
    }

    // a refusal only the press finds, nowhere to land, stays on the chip a moment then the live state takes over
    internal JumpBar JumpState(User user)
    {
        if (_jumpRefusals.TryGetValue(user, out var refusal))
        {
            if ((World?.Time.TotalTime ?? 0.0) < refusal.Until && !user.IsDestroyed)
                return refusal.Bar;
            _jumpRefusals.Remove(user);
        }
        return PersonJump.Check(user);
    }

    internal void JumpTo(User user)
    {
        var world = user.World;
        var dashWorld = World;
        if (user.IsLocal || world == null || world.IsDestroyed)
            return;
        world.RunSynchronously(() =>
        {
            if (user.IsDestroyed)
                return;
            var bar = PersonJump.Go(user);
            dashWorld?.RunSynchronously(() =>
            {
                if (IsDestroyed)
                    return;
                if (bar == JumpBar.None)
                {
                    _jumpRefusals.Remove(user);
                    UserspaceDashboard.LocalInstance?.Close();
                    return;
                }
                _jumpRefusals[user] = (bar, (World?.Time.TotalTime ?? 0.0) + FeedbackSeconds);
                _usersView?.RefreshValues();
                MarkDirty();
            });
        });
    }

    // CHAT PAGE
    // the worlds own chat, the same lines the chat box shows, so a headset has somewhere to read and write them - xlinka

    private void BuildChatPage(Slot page)
    {
        _chatPage = page;
        _chatPanel = new SessionChatPanel(_fonts);
        _chatPanel.Attach(page, ContentLeft, ContentRight, () => World?.Time.TotalTime ?? 0.0, MarkDirty);
        _chatPanel.Bind(_world);
    }

    // PERMISSIONS PAGE
    // roles are presets over the HARD gate, host decides and the sync layer refuses all others whatever the UI drew

    private void BuildPermissionsPage(Slot page)
    {
        _permissionsPage = page;
        _permissionsPanel = new SessionPermissionsPanel();
        _permissionsPanel.Attach(page, _style);
    }
}
