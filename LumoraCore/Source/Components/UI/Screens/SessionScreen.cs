// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
public sealed partial class SessionScreen : WidgetScreen
{
    public const string KindNote = "sessionnote";
    public const string KindUser = "sessionuser";
    public const string KindProse = "sessionprose";

    internal enum Page
    {
        Settings,
        Users,
        Chat,
        // Roles and Abilities only show while one of these three is open
        Permissions,
        Roles,
        Abilities,
        Saving,
    }

    private const float SideRoom = 20f;
    private const float TopRoom = 16f;
    private const float FootRoom = 14f;
    private const float TitleHeight = 24f;
    private const float LineHeight = 16f;
    private const float LineSize = 12.5f;
    private const float HeadGap = 12f;
    private const float ButtonHeight = 32f;
    private const float RefreshInterval = 0.25f;
    private const float FeedbackSeconds = 1.8f;
    internal static readonly color Hue = ActionColour.Of(ActionColour.Session);

    private readonly SettingsFonts _fonts = new();
    private ListingStyle _style = new ListingStyle();
    private World? _world;
    private FocusManager? _focusManager;
    private bool _localeHooked;
    private float _accum;

    private RectTransform? _root;
    private BigSideList? _side;
    private Slot? _body;
    private Slot? _titleHost;
    private Text? _title;
    private Text? _line;
    private BigAction? _inviteButton;
    private BigAction? _resetButton;
    private SessionHeadCard? _card;
    private Worlds.ThumbnailCache? _previewCache;
    private BigEmpty? _nothing;
    private Page _page = Page.Settings;
    private (float Width, Page Page, int Lines) _laid;

    private Slot? _settingsPage;
    private Slot? _usersPage;
    private Slot? _chatPage;
    private Slot? _permissionsPage;
    private Slot? _inviteHost;
    private SessionPermissionsPanel? _permissionsPanel;
    private SessionInvitePicker? _invitePicker;
    private SessionChatPanel? _chatPanel;

    internal SessionInvitePicker? InvitePicker => _invitePicker;

    public SessionPermissionsPanel? PermissionsPanel => _permissionsPanel;

    internal SessionChatPanel? ChatPanel => _chatPanel;

    internal Page ShownPage => _page;
    internal BigSideList? Side => _side;
    internal string TitleShown => _title?.Content.Value ?? string.Empty;
    internal string LineShown => _line?.Content.Value ?? string.Empty;

    protected internal override bool ToEdges => true;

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
    // the page on show rebinds on a short interval, every write underneath is equality gated
    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (!Slot.ActiveSelf.Value || _side == null)
            return;

        Lay();
        FitRows();
        RefreshScrollbars();
        if (IsPermissions(_page))
            _permissionsPanel?.Tick(delta);
        _invitePicker?.Tick();
        _chatPanel?.Tick(delta, _page == Page.Chat && _invitePicker?.IsShown != true);
        if (_faces.Tick())
            _usersView?.RefreshValues();

        _accum += delta;
        if (_accum < RefreshInterval)
            return;
        _accum = 0f;

        if (!ReferenceEquals(FocusedWorld, _world))
        {
            RebuildForFocusedWorld();
            return;
        }

        ApplyHead();
        if (_page is Page.Settings or Page.Saving)
        {
            if (SettingsShapeChanged())
                RebuildSettings();
            else
                RefreshSettings();
        }
        else if (_page == Page.Users)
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
        // dropdowns and strips hold resolved strings, a language switch has to rebuild the items
        RebuildSettings();
        RebuildUsers();
        _permissionsPanel?.OnLocaleChanged();
        _chatPanel?.OnLocaleChanged();
        _laid = default;
        ApplyHead();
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
            _openPerson = null;
        }
        _world = FocusedWorld;
        ApplyHead();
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

    private bool Live => _world is { IsDestroyed: false };

    private static bool IsPermissions(Page page) => page is Page.Permissions or Page.Roles or Page.Abilities;

    protected override void BuildContent(UIBuilder builder)
    {
        ResolveDashboard();
        var dash = _dashboard!;
        _fonts.Regular = dash.Font.Target;
        _fonts.Semibold = dash.FontSemibold.Target;
        _fonts.Bold = dash.FontBold.Target;
        _style = BuildStyle();

        var root = builder.Current;
        _root = root.GetComponent<RectTransform>();
        _side = new BigSideList(dash, root, Hue, id => SelectPage((Page)id));
        _side.Add((int)Page.Settings, "settings", SessionLocale.TabSettings);
        _side.Add((int)Page.Users, "friends", SessionLocale.TabUsers);
        _side.Add((int)Page.Chat, "chat", SessionLocale.TabChat);
        _side.Add((int)Page.Permissions, "shield", SessionLocale.TabPermissions);
        _side.Add((int)Page.Roles, "shield", PermissionLocale.Roles, under: true);
        _side.Add((int)Page.Abilities, "shield", PermissionLocale.Caps, under: true);
        _side.Add((int)Page.Saving, "save", SessionLocale.SectionSaving);
        _side.SetShown((int)Page.Roles, false);
        _side.SetShown((int)Page.Abilities, false);

        _body = SettingsUI.Fill(_side.Content, "Body", SideRoom, FootRoom, SideRoom, TopRoom);
        _previewCache = new Worlds.ThumbnailCache(this, root.AddSlot("PreviewAssets"));
        _card = new SessionHeadCard(dash, _fonts, SettingsUI.Child(_body, "HeadCard", new float2(0f, 1f), float2.One, new float2(0f, -SessionHeadCard.Height), float2.Zero), _previewCache, OpenInvites);
        _titleHost = SettingsUI.Child(_body, "Title", new float2(0f, 1f), float2.One, float2.Zero, float2.Zero);
        _title = SettingsUI.Label(_titleHost, "Text", _fonts.Strong, 20f, DashTheme.Text, TextHorizontalAlignment.Left, new float2(0f, 1f), float2.One, float2.Zero, float2.Zero).Shrinks();
        _title.HitTarget.Value = false;
        _line = SettingsUI.Label(_titleHost, "Line", _fonts.Body, LineSize, DashTheme.TextDim, TextHorizontalAlignment.Left, new float2(0f, 1f), float2.One, float2.Zero, float2.Zero);
        _line.WordWrap.Value = true;
        _line.VerticalAlignment.Value = TextVerticalAlignment.Top;
        _line.HitTarget.Value = false;
        _inviteButton = new BigAction(dash, SettingsUI.Child(_titleHost, "Invite", float2.One, float2.One, float2.Zero, float2.Zero), "plus", InviteLocale.Invite, Hue, BigAction.Look.Main, OpenInvites);
        _resetButton = new BigAction(dash, SettingsUI.Child(_titleHost, "Reset", float2.One, float2.One, float2.Zero, float2.Zero), "undo", PermissionLocale.CapsReset, Hue, BigAction.Look.Plain, () => _permissionsPanel?.ResetCapsToMode());

        _settingsPage = SettingsUI.Fill(_body, "Settings");
        BuildSettingsPage(_settingsPage);
        _usersPage = SettingsUI.Fill(_body, "Users");
        BuildUsersPage(_usersPage);
        _chatPage = SettingsUI.Fill(_body, "Chat");
        _chatPanel = new SessionChatPanel(_fonts);
        _chatPanel.Attach(_chatPage, () => World?.Time.TotalTime ?? 0.0, MarkDirty);
        _permissionsPage = SettingsUI.Fill(_body, "Permissions");
        _permissionsPanel = new SessionPermissionsPanel();
        _permissionsPanel.Attach(_permissionsPage, _style);
        _inviteHost = SettingsUI.Fill(_body, "InviteHost");
        _invitePicker = new SessionInvitePicker(_fonts);
        _invitePicker.Build(dash, _inviteHost, MarkDirty);
        _invitePicker.Closed += () => SelectPage(_page);
        _nothing = new BigEmpty(dash, _body, Hue);
        _nothing.Say(SessionLocale.NoWorld, "session");

        if (!_localeHooked)
        {
            LocaleManager.Changed += OnLocaleChanged;
            _localeHooked = true;
        }

        SelectPage(Page.Settings);
    }

    // house palette not ListingStyle defaults, theyre raw literals that skip the themes sRGB decode and come out
    // two bloody stops too bright -xlinka
    private ListingStyle BuildStyle() => new ListingStyle
    {
        Font = _fonts.Body,
        CornerRadius = DashTheme.RadiusControl,
        RowHeight = SettingsMetrics.RowHeight,
        RowSpacing = DashTheme.Gap,
        RowFill = BigPaint.Card,
        RowBorder = BigPaint.CardRim,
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

    private ListingView AttachListing(Slot page, ListingTemplateMapper templates, ListingItemSource items, out DashScrollbar bar)
    {
        var viewport = SettingsUI.Fill(page, "Viewport");
        var view = ListingView.Attach(viewport, _style, templates, items);
        // a drag-scroll starting on a toggle must not flip it - xlinka
        if (view.Scroll != null)
            view.Scroll.RowsActOnRelease.Value = true;
        bar = BigPane.SlimBar(page);
        bar.Bind(view.Scroll, SettingsUI.Rect(viewport),
            view.ContentSlot == null ? null : SettingsUI.Rect(view.ContentSlot), MarkDirty);
        return view;
    }

    private void RefreshScrollbars()
    {
        _settingsBar?.Refresh();
        _usersBar?.Refresh();
        _permissionsPanel?.RefreshScrollbar();
        _chatPanel?.RefreshScrollbar();
    }

    // the picker takes the page's place while it is open, pressing a row on the left closes it
    public void OpenInvites()
    {
        if (_invitePicker == null)
            return;
        _invitePicker.Show(_world);
        ShowParts();
    }

    // joined and left notices open this page - xlinka
    public void ShowUsers()
    {
        _ = ContentSlot;
        SelectPage(Page.Users);
    }

    internal void SelectPage(Page page)
    {
        bool same = _page == page;
        _page = page;
        _invitePicker?.Hide(notify: false);
        _side?.Select((int)page);
        _side?.SetShown((int)Page.Roles, IsPermissions(page));
        _side?.SetShown((int)Page.Abilities, IsPermissions(page));
        if (IsPermissions(page))
            _permissionsPanel?.Show(page switch
            {
                Page.Roles => SessionPermissionsPanel.Part.Roles,
                Page.Abilities => SessionPermissionsPanel.Part.Abilities,
                _ => SessionPermissionsPanel.Part.People,
            });
        if (!same && page is Page.Settings or Page.Saving)
            ShowSettingsPath();
        ApplyHead();
        ShowParts();
        // a page coming up may show a stale world, its rows were last bound when it was last visible
        _accum = RefreshInterval;
        World?.RunInUpdates(2, RefreshScrollbars);
    }

    private void ShowParts()
    {
        bool picking = _invitePicker?.IsShown == true;
        bool live = Live;
        void Show(Slot? part, bool on)
        {
            if (part != null && !part.IsDestroyed)
                ListingStyle.SetActive(part, on);
        }
        Show(_card?.Slot, live && !picking && _page == Page.Settings);
        Show(_titleHost, !picking && (_page != Page.Settings || !live));
        Show(_settingsPage, live && !picking && _page is Page.Settings or Page.Saving);
        Show(_usersPage, live && !picking && _page == Page.Users);
        Show(_chatPage, live && !picking && _page == Page.Chat);
        Show(_permissionsPage, live && !picking && IsPermissions(_page));
        Show(_inviteHost, picking);
        Show(_nothing?.Slot, !live && !picking);
        _laid = default;
        MarkDirty();
    }

    private void ApplyHead()
    {
        if (_title == null || _line == null || _side == null)
            return;
        var world = Live ? _world : null;
        int people = world?.GetAllUsers().Count ?? 0;
        _side.SetCount((int)Page.Users, people);
        if (_nothing != null && _nothing.Slot.ActiveSelf.Value != (world == null && _invitePicker?.IsShown != true))
            ShowParts();
        _card?.Bind(world);
        ListingStyle.SetText(_title, (_page switch
        {
            Page.Users => SessionLocale.TabUsers,
            Page.Chat => SessionLocale.TabChat,
            Page.Permissions => SessionLocale.TabPermissions,
            Page.Roles => PermissionLocale.Roles,
            Page.Abilities => PermissionLocale.Caps,
            Page.Saving => SessionLocale.SectionSaving,
            _ => SessionLocale.TabSettings,
        }).Resolve());
        ListingStyle.SetText(_line, world == null ? string.Empty : _page switch
        {
            Page.Users => SessionLocale.PeopleOf(people, world.Configuration?.MaxUsers.Value ?? 16).Resolve(),
            Page.Chat => SessionLocale.ChatLine.Resolve(),
            Page.Permissions => _permissionsPanel?.Intro.Resolve() ?? string.Empty,
            Page.Roles => PermissionLocale.RolesNote.Resolve(),
            Page.Abilities => PermissionLocale.CapsLegend.Resolve(),
            Page.Saving => SessionLocale.SavingLine.Resolve(),
            _ => string.Empty,
        });
        bool invites = world != null && _page == Page.Users;
        ListingStyle.SetActive(_inviteButton!.Slot, invites);
        if (invites)
            SessionHeadCard.PaintInvite(_inviteButton, world!);
        ListingStyle.SetActive(_resetButton!.Slot, world != null && _page == Page.Abilities && _permissionsPanel?.IsHost == true);
    }

    private void Lay()
    {
        float width = _root?.ArrangedRect.width ?? 0f;
        if (width <= 1f || _side == null || _line == null)
            return;
        _side.Layout(width, _root!.ArrangedRect.height);
        float room = width - (_side.Folded ? 0f : BigSideList.Width + 1f) - SideRoom * 2f;
        var button = _inviteButton!.Slot.ActiveSelf.Value ? _inviteButton : _resetButton!.Slot.ActiveSelf.Value ? _resetButton : null;
        float side = button == null ? 0f : BigAction.WidthFor(button.Word) + 16f;
        int lines = _line.Content.Value.Length == 0 ? 0 : System.Math.Min(3, BigAction.LinesFor(_line.Content.Value, LineSize, room - side));
        var now = (width, _page, lines);
        if (now == _laid)
            return;
        _laid = now;
        _card!.Layout(room);
        float head = TitleHeight + lines * LineHeight;
        SettingsUI.SetOffsets(SettingsUI.Rect(_titleHost!), new float2(0f, -head - 2f), float2.Zero);
        SettingsUI.SetOffsets(SettingsUI.Rect(_title!.Slot), new float2(0f, -TitleHeight), new float2(-side, 0f));
        SettingsUI.SetOffsets(SettingsUI.Rect(_line.Slot), new float2(0f, -head - 2f), new float2(-side, -TitleHeight));
        if (button != null)
            SettingsUI.SetOffsets(SettingsUI.Rect(button.Slot), new float2(-(side - 16f), -4f - ButtonHeight), new float2(0f, -4f));
        float top = _page == Page.Settings ? SessionHeadCard.Height + HeadGap : MathF.Max(head, button == null ? 0f : ButtonHeight + 4f) + HeadGap;
        foreach (var page in new[] { _settingsPage, _usersPage, _chatPage, _permissionsPage })
            SettingsUI.SetOffsets(SettingsUI.Rect(page!), float2.Zero, new float2(0f, -top));
        MarkDirty();
    }
}
