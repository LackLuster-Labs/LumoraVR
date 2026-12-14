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
using Lumora.Core.WorldBrowsing;
using WorldTags = Lumora.Nexus.Cloud.WorldTags;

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
    private WorldSettings? _settingsConfig;
    private bool _settingsHostedForGroup;
    private bool _settingsListed;
    private bool _settingsSignedIn;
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

    // groups this account may host for, read once each time the screen opens
    private readonly List<HostGroupOption> _hostGroups = new();
    private bool _hostGroupsFetching;
    private bool _hostGroupsLoaded;

    // what this screen asked the session's listing for, shown until the world's own update has taken it so a picked
    // pill doesn't flick back for a frame
    private string? _askedDescription;
    private string? _askedLanguage;
    private string? _askedCategory;
    private List<string>? _askedMoods;

    internal SessionInvitePicker? InvitePicker => _invitePicker;

    public SessionPermissionsPanel? PermissionsPanel => _permissionsPanel;

    internal SessionChatPanel? ChatPanel => _chatPanel;

    private static World? FocusedWorld => Lumora.Core.Engine.Current?.WorldManager?.FocusedWorld;

    protected override void OnShow()
    {
        base.OnShow();
        SubscribeFocus();
        _hostGroupsLoaded = false;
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
        if (!ReferenceEquals(_world, FocusedWorld))
        {
            _previewCache?.Clear();
            _askedDescription = null;
            _askedLanguage = null;
            _askedCategory = null;
            _askedMoods = null;
        }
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
        templates.Map<ListingDropdown>(new SettingsDropdownTemplate(_fonts) { Fit = _settingsFit });
        templates.Map<SessionManyItem>(new SessionManyTemplate(_fonts) { Fit = _settingsFit });
        _settingsView = AttachListing(page, "Settings", templates, _settingsItems, out var bar);
        _settingsBar = bar;
    }

    // item set changes shape when the config reaches a guest, authority changes, or group hosting changes
    private Lumora.Core.PublishedWorldCopies.State _settingsCopyState;

    private static bool HasListing(World world)
        => !Management.WorldManager.IsLocalHome(world) && world.Session?.Metadata != null;

    private bool SettingsShapeChanged()
    {
        var world = _world;
        if (world == null || world.IsDestroyed)
            return _settingsConfig != null;
        var config = world.Configuration;
        if (config == null)
            return _settingsConfig != null;
        return !ReferenceEquals(config, _settingsConfig)
            || world.IsAuthority != _settingsAuthority
            || HasListing(world) != _settingsListed
            || HostForGroups.SignedIn != _settingsSignedIn
            || (config.HostGroupId.Value.Length > 0) != _settingsHostedForGroup
            || Lumora.Core.PublishedWorldCopies.StateOf(world) != _settingsCopyState;
    }

    private void RebuildSettings()
    {
        if (_settingsView == null)
            return;
        _settingsItems.ClearAll();
        _settingsConfig = null;

        var world = _world;
        if (world == null || world.IsDestroyed)
        {
            AddSettingsNote("none", SessionLocale.NoWorld);
            return;
        }
        _settingsAuthority = world.IsAuthority;
        _settingsListed = HasListing(world);
        _settingsSignedIn = HostForGroups.SignedIn;
        if (!_settingsSignedIn)
        {
            _hostGroups.Clear();
            _hostGroupsLoaded = false;
        }

        var config = world.Configuration;
        if (config == null)
        {
            AddSettingsNote("syncing", SessionLocale.Syncing);
            return;
        }
        _settingsConfig = config;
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
        // a session the lists can know about, the local world and a world with no session never get listed
        bool listed = _settingsListed;
        if (host && listed)
        {
            _settingsItems.AddRoot(new ListingTextField("world.description", SessionLocale.Description)
            {
                DetailText = SessionLocale.DescriptionHint,
                Read = () => Asked(ref _askedDescription, config.Description.Value ?? string.Empty),
                Write = value => AskListing(world, new SessionListing { Description = _askedDescription = value.Trim() }),
                Placeholder = SessionLocale.DescriptionPlaceholder.Resolve(),
                MaxLength = SessionListing.DescriptionLimit,
            });
        }
        else
        {
            _settingsItems.AddRoot(new ListingLabel("world.description", SessionLocale.Description,
                () => string.IsNullOrWhiteSpace(config.Description.Value)
                    ? SessionLocale.NoDescription.Resolve()
                    : config.Description.Value)
            {
                Kind = KindProse,
            });
        }
        if (!Management.WorldManager.IsLocalHome(world))
            AddWorldTags(world, config);
        AddSlider(world, "world.maxusers", SessionLocale.MaxUsers, default, 1f, 64f, 1f,
            () => config.MaxUsers.Value, v => config.MaxUsers.Value = (int)MathF.Round(v),
            v => ((int)MathF.Round(v)).ToString());
        AddToggle(world, "world.allowjoin", SessionLocale.AllowJoining, SessionLocale.AllowJoiningHint,
            () => config.AllowJoin.Value, v => config.AllowJoin.Value = v);

        _settingsItems.AddRoot(new ListingHeader("h.access", SessionLocale.SectionAccess));
        if (listed)
            AddHostFor(world, config);
        AddAccess(world, config);
        AddToggle(world, "access.hide", SessionLocale.HideFromLists, SessionLocale.HideFromListsHint,
            () => config.HideFromSessionLists.Value, v => config.HideFromSessionLists.Value = v);
        AddMature(world, config);

        if (listed)
        {
            _settingsItems.AddRoot(new ListingHeader("h.listing", SessionLocale.SectionListing));
            AddListing(world);
        }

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

    private void AddWorldTags(World world, WorldSettings config)
    {
        string ReadTags() => string.Join(", ", WorldTags.Clean(config.Tags));
        if (!world.IsAuthority)
        {
            _settingsItems.AddRoot(new ListingLabel("world.tags", SessionLocale.Tags, ReadTags));
            return;
        }

        ListingTextField field = null!;
        field = new ListingTextField("world.tags", SessionLocale.Tags)
        {
            DetailText = SessionLocale.TagsHint,
            Read = ReadTags,
            Write = SaveTags,
            MaxLength = WorldTags.MaxTags * (WorldTags.MaxLength + 2),
        };
        _settingsItems.AddRoot(field);

        void SaveTags(string text)
        {
            var tags = new List<string>();
            foreach (string raw in text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (WorldTags.Normalize(raw) is not { } tag || (tags.Count == WorldTags.MaxTags && !tags.Contains(tag)))
                {
                    field.DetailText = SessionLocale.TagsInvalid;
                    _settingsView?.RefreshValues();
                    return;
                }
                if (!tags.Contains(tag))
                    tags.Add(tag);
            }
            field.DetailText = SessionLocale.TagsHint;
            if (string.Join(", ", tags) == ReadTags())
                return;
            world.RunSynchronously(() => EditConfig(world, () =>
            {
                if (world.Configuration != config || config.IsDestroyed)
                    return;
                config.Tags.Clear();
                config.Tags.AddRange(tags);
            }));
        }
    }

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

    // a group's session or nobody's, the same choice the New World panel offers before a start. host only, from the
    // groups this account may host for. a guest sees the group when there is one
    private void AddHostFor(World world, WorldSettings config)
    {
        string current = config.HostGroupId.Value ?? string.Empty;
        if (!world.IsAuthority)
        {
            // the group's tag rides on the host's listing, a guest's own session never has it
            if (current.Length > 0)
                _settingsItems.AddRoot(new ListingLabel("access.hostfor.current", HostForGroups.Label,
                    () => GuestListing(world) is { GroupTag.Length: > 0 } listed ? listed.GroupTag : GroupSessionTags.WorldShortTag(world)));
            return;
        }
        EnsureHostGroups();
        var groups = new List<HostGroupOption>(_hostGroups);
        // a group this account can't host for any more still shows, picked, so the row never reads as Nobody
        if (current.Length > 0 && groups.FindIndex(g => g.Id == current) < 0)
        {
            string tag = GroupSessionTags.WorldShortTag(world);
            groups.Add(new HostGroupOption(current, tag, tag, config.AccessLevel.Value == World.WorldAccessLevel.GroupMembers));
        }
        if (groups.Count == 0)
        {
            if (!_settingsSignedIn || _hostGroupsFetching)
                _settingsItems.AddRoot(new ListingLabel("access.hostfor.pending", HostForGroups.Label,
                    () => (_settingsSignedIn ? SessionLocale.LoadingGroups : SessionLocale.SignInFirst).Resolve()));
            else
                _settingsItems.AddRoot(new ListingAction("access.hostfor.retry", HostForGroups.Label)
                {
                    DetailText = SessionLocale.NoGroups,
                    ButtonLabel = SessionLocale.RefreshGroups,
                    Invoke = () =>
                    {
                        _hostGroupsLoaded = false;
                        RebuildSettings();
                    },
                });
            return;
        }
        var options = new List<string>(groups.Count + 1) { HostForGroups.Nobody.Resolve() };
        var details = new List<string>(groups.Count + 1) { string.Empty };
        foreach (var group in groups)
        {
            options.Add(group.Name.Length > 0 ? group.Name : group.Label);
            details.Add(group.Tag);
        }
        _settingsItems.AddRoot(new ListingDropdown("access.hostfor", HostForGroups.Label)
        {
            DetailText = SessionLocale.HostForHint,
            Options = options,
            OptionDetails = details,
            Read = () =>
            {
                string id = config.HostGroupId.Value ?? string.Empty;
                if (id.Length == 0)
                    return 0;
                int at = groups.FindIndex(g => g.Id == id);
                return at < 0 ? -1 : at + 1;
            },
            Write = index =>
            {
                if (index == 0)
                    SwitchGroup(world, null);
                else if (index > 0 && index <= groups.Count)
                    SwitchGroup(world, groups[index - 1]);
            },
        });
    }

    // each group starts on its own tier like a fresh start for it. Nobody goes back to Private, never the account's
    // default, so taking a running session off a group never opens it wider than you asked -xlinka
    private void SwitchGroup(World world, HostGroupOption? group)
    {
        var hosting = group is { } picked ? new GroupHosting(picked.Id, picked.Tag, picked.MembersOnly) : null;
        world.RunSynchronously(() => GroupHostingSwitch.Apply(world, hosting, World.WorldAccessLevel.Private));
        _accum = RefreshInterval;
        MarkDirty();
    }

    private void EnsureHostGroups()
    {
        if (_hostGroupsFetching || _hostGroupsLoaded || !HostForGroups.SignedIn)
            return;
        _hostGroupsFetching = true;
        StartTask(async () =>
        {
            var options = await HostForGroups.FetchAsync();
            await WorldContext.ToWorld();
            _hostGroupsFetching = false;
            if (IsDestroyed)
                return;
            _hostGroupsLoaded = HostForGroups.SignedIn;
            _hostGroups.Clear();
            if (_hostGroupsLoaded)
                _hostGroups.AddRange(options);
            RebuildSettings();
            MarkDirty();
        });
    }

    // what the session lists show about it, the same language, category and moods the New World panel asks for.
    // the host's live listing is the truth, a guest reads what the directory lists, the session's own tags stay with
    // the host
    private void AddListing(World world)
    {
        if (!world.IsAuthority)
        {
            _settingsItems.AddRoot(new ListingLabel("listing.language", SessionLocale.Language,
                () => GuestListing(world) is { Language.Length: > 0 } listed ? WorldBrowsingWords.Language(listed.Language) : SessionLocale.NotSet.Resolve()));
            _settingsItems.AddRoot(new ListingLabel("listing.category", SessionLocale.Category,
                () => GuestListing(world) is { Category.Length: > 0 } listed ? WorldBrowsingWords.Category(listed.Category) : SessionLocale.NotSet.Resolve()));
            _settingsItems.AddRoot(new ListingLabel("listing.moods", SessionLocale.Moods,
                () => GuestListing(world) is { Moods.Count: > 0 } listed ? MoodWords(listed.Moods) : SessionLocale.NotSet.Resolve()));
            return;
        }

        var languages = new List<string> { string.Empty };
        languages.AddRange(SessionLanguages.All);
        var languageNames = new List<string>(languages.Count);
        foreach (var code in languages)
            languageNames.Add(code.Length == 0 ? SessionLocale.NotSet.Resolve() : WorldBrowsingWords.Language(code));
        _settingsItems.AddRoot(new ListingDropdown("listing.language", SessionLocale.Language)
        {
            DetailText = SessionLocale.LanguageHint,
            Options = languageNames,
            Read = () => languages.IndexOf(Asked(ref _askedLanguage, WorldDirectory.ReadListing(world).Language ?? string.Empty)),
            Write = index =>
            {
                if (index >= 0 && index < languages.Count)
                    AskListing(world, new SessionListing { Language = _askedLanguage = languages[index] });
            },
        });

        var categories = new List<string> { string.Empty };
        categories.AddRange(SessionCategories.All);
        var categoryNames = new List<string>(categories.Count);
        foreach (var id in categories)
            categoryNames.Add(id.Length == 0 ? SessionLocale.NotSet.Resolve() : WorldBrowsingWords.Category(id));
        _settingsItems.AddRoot(new SessionChoiceItem("listing.category", SessionLocale.Category)
        {
            Kind = KindChoice,
            DetailText = SessionLocale.CategoryHint,
            Options = categoryNames,
            Read = () => categories.IndexOf(Asked(ref _askedCategory, WorldDirectory.ReadListing(world).Category ?? string.Empty)),
            Write = index =>
            {
                if (index >= 0 && index < categories.Count)
                    AskListing(world, new SessionListing { Category = _askedCategory = categories[index] });
            },
        });

        var moodNames = new List<string>(SessionMoods.All.Count);
        foreach (var id in SessionMoods.All)
            moodNames.Add(WorldBrowsingWords.Mood(id));
        _settingsItems.AddRoot(new SessionManyItem("listing.moods", SessionLocale.Moods)
        {
            DetailText = SessionLocale.MoodsHint,
            Options = moodNames,
            IsPicked = index => CurrentMoods(world).Contains(SessionMoods.All[index]),
            Toggle = index =>
            {
                var moods = new List<string>(CurrentMoods(world));
                string id = SessionMoods.All[index];
                if (!moods.Remove(id))
                {
                    if (moods.Count >= SessionMoods.Max)
                        moods.RemoveAt(0);
                    moods.Add(id);
                }
                _askedMoods = moods;
                AskListing(world, new SessionListing { Moods = moods });
            },
        });
    }

    private List<string> CurrentMoods(World world)
    {
        var live = WorldDirectory.ReadListing(world).Moods ?? Array.Empty<string>();
        if (_askedMoods != null && SameMoods(_askedMoods, live))
            _askedMoods = null;
        return _askedMoods ?? new List<string>(live);
    }

    private static bool SameMoods(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        if (a.Count != b.Count)
            return false;
        for (int i = 0; i < a.Count; i++)
        {
            if (!string.Equals(a[i], b[i], StringComparison.Ordinal))
                return false;
        }
        return true;
    }

    // the asked value until the live one matches it, then the live one again
    private static string Asked(ref string? asked, string live)
    {
        if (asked != null && string.Equals(asked, live, StringComparison.Ordinal))
            asked = null;
        return asked ?? live;
    }

    private void AskListing(World world, SessionListing listing)
    {
        if (world == null || world.IsDestroyed || !world.IsAuthority)
            return;
        WorldDirectory.SetListing(world, listing);
        _settingsView?.RefreshValues();
        MarkDirty();
    }

    private static LiveSession? GuestListing(World world)
    {
        string id = world.SessionID.Value ?? string.Empty;
        if (id.Length == 0)
            return null;
        foreach (var session in WorldDirectory.Sessions(new SessionFilter { IncludeOpenHere = true }))
        {
            if (string.Equals(session.SessionId, id, StringComparison.Ordinal))
                return session;
        }
        return null;
    }

    private static string MoodWords(IReadOnlyList<string> moods)
    {
        var words = new List<string>(moods.Count);
        foreach (var id in moods)
            words.Add(WorldBrowsingWords.Mood(id));
        return string.Join(", ", words);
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

    // view only from the row, the same answer the question gives
    internal void LetLook(User user)
    {
        var world = user.World;
        if (user.IsLocal || world == null || world.IsDestroyed)
            return;
        string name = SessionPermissionsPanel.DisplayName(user);
        ModalHost.Confirm(_usersPage, EditConsentLocale.LetLookTitle(name),
            EditConsentLocale.LetLookMessage(name, EditConsentDashboardPrompter.WorldName(world)), EditConsentLocale.ViewOnly, () =>
            {
                if (user.IsDestroyed || world.IsDestroyed)
                    return;
                world.RunSynchronously(() =>
                {
                    if (!user.IsDestroyed)
                        Networking.Session.SessionEditConsent.GrantLook(world, user);
                });
                _usersView?.RefreshValues();
            }, destructive: false);
    }

    internal void StopLook(User user)
    {
        var world = user.World;
        if (user.IsLocal || world == null || world.IsDestroyed)
            return;
        world.RunSynchronously(() =>
        {
            if (!user.IsDestroyed)
                Networking.Session.SessionEditConsent.StopLook(world, user);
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
