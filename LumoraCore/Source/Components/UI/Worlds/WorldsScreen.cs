// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Assets;
using Lumora.Core.Components.Network;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Core.Localization;
using Lumora.Core.Management;
using Lumora.Core.Math;
using Lumora.Core.Networking.Session;
using Lumora.Core.Social;
using Lumora.Core.Templates;
using Lumora.Core.WorldBrowsing;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// the Advanced world browser. a front page of shelves (worlds open here, where friends are, what is going on now by
// what it's for, featured, popular, new, your lists, where you were), search with sort and filters, a world page with
// every live session laid out honestly, the start-a-session sheet and a join you can always back out of. data comes
// from WorldDirectory, the screen only draws it -xlinka
[ComponentCategory("Hidden")]
public sealed partial class WorldsScreen : WidgetScreen, IDashboardKeyInput
{
    private const float StatusHeight = 20f;
    private const float BackWidth = 84f;
    private const float SectionHeaderHeight = 24f;
    private const float PillGap = 6f;
    private const float PagerHeight = 24f;

    // fresh viewport sits at the RectTransform default 100x100 until a layout pass and sizing off that gives a
    // bollocks range. same sentinel as the other scrolling screens
    private const float LaidOutViewportFloor = 100f;

    // rail entries, values are the sidebar's int ids
    private enum Place { Browse, Search, Saved, Recent, Open, Mine }

    private enum Page { Browse, Results, Detail, Create, Publish, HostAs }

    private enum DetailKind { None, Live, Open, Published }

    // with more than one text field the keyboard focus has to be explicit, None takes no input
    private enum FieldFocus { None, Query }

    private const int QueryMax = 48;

    private BrowserParts _parts = null!;
    private ThumbnailCache _thumbnails = null!;
    private FilterSidebar _sidebar = null!;
    private PeoplePictureCache _faces = null!;
    private int _facesLanded;

    private Place _place = Place.Browse;
    private Page _page = Page.Browse;
    private FieldFocus _focus = FieldFocus.None;
    private string _query = string.Empty;

    // chrome, built once
    private Slot _backSlot = null!;
    private Text _backName = null!;
    private Slot _querySlot = null!;
    private RoundedPanel _queryPanel = null!;
    private Text _queryLabel = null!;
    private PillButton _clearQuery = null!;
    private Slot _pagesSlot = null!;
    private Text _statusLabel = null!;
    private Slot _statusRow = null!;
    private JoinBar _joinBar = null!;
    private PublishedFeed _feed = null!;
    private PublishPage _publishPage = null!;
    private HostAsPage _hostAsPage = null!;

    private bool _dataDirty = true;
    private bool _structural;
    private float _refreshCountdown;
    private int _seenRevision = -1;
    private DateTime _revisionAt = DateTime.UtcNow;
    private int _statusToken;
    private string _message = string.Empty;
    private color _messageColor = DashTheme.TextDim;

    private Management.WorldManager? _hookedManager;
    private FocusManager? _hookedFocus;
    private bool _hookedJoin;

    // worlds open on this machine, re-read every pass
    private readonly List<World> _openWorlds = new();
    private readonly Dictionary<string, World> _worldsByKey = new(StringComparer.Ordinal);
    private readonly Dictionary<World, string> _keysByWorld = new();
    private int _nextWorldKey;

    // local user's groups, for the My groups filter. read on show, never written by a session
    private readonly HashSet<string> _myGroupIds = new(StringComparer.Ordinal);
    private bool _myGroupsFetching;

    private static Management.WorldManager? Manager => Lumora.Core.Engine.Current?.WorldManager;

    private static readonly LocaleText BrowsePlace = "Worlds.Place.Browse".AsLocale("Browse");
    private static readonly LocaleText SearchPlace = "Worlds.Place.Search".AsLocale("Search");
    private static readonly LocaleText SavedPlace = "Worlds.Place.Saved".AsLocale("Saved");
    private static readonly LocaleText RecentPlace = "Worlds.Place.Recent".AsLocale("Recent");
    private static readonly LocaleText OpenPlace = "Worlds.Place.Open".AsLocale("Open here");
    private static readonly LocaleText MinePlace = "Worlds.Filter.Mine".AsLocale("My Worlds");
    private static readonly LocaleText NewWorldAction = "Worlds.Sidebar.NewWorld".AsLocale("+ New World");
    private static readonly LocaleText BackLabel = "Worlds.Back".AsLocale("‹ Back");
    private static readonly LocaleText ClearLabel = "Worlds.Query.Clear".AsLocale("Clear");
    private static readonly LocaleText RefreshLabel = "Worlds.Refresh".AsLocale("Refresh");
    private static readonly LocaleText QueryHint = "Worlds.Query.Search".AsLocale("Search worlds, creators and tags");
    private static readonly LocaleText CurrentWord = "Worlds.Current".AsLocale("Current");
    private static readonly LocaleText HostingWordShort = "Session.Hosting".AsLocale("Hosting");
    private static readonly LocaleText GuestWord = "Session.Guest".AsLocale("Guest");
    private static readonly LocaleText UnnamedWorld = "Worlds.Session.UnnamedWorld".AsLocale("(unnamed world)");
    private static readonly LocaleText HostedWord = "Worlds.Published.Hosted".AsLocale("Now hosting '{0}'.");
    private static readonly LocaleText JoinFailedWord = "Worlds.Join.Failed".AsLocale("Couldn't join '{0}': {1}");

    private static LocaleText UsersWord(int count) => "Worlds.Card.Users".AsLocale("{0, plural, one {# user} other {# users}}", count);
    private static LocaleText HostedBy(string hosts) => "Worlds.Detail.HostedBy".AsLocale("Hosted by {0}", hosts);
    private static LocaleText Switching(string name) => "Worlds.Switching".AsLocale("Switching to '{0}'…", name);
    private static LocaleText JoinBusy(string name) => "Worlds.Join.Busy".AsLocale("Already joining '{0}' - one at a time.", name);
    private static LocaleText Joining(string name) => "Worlds.Join.Joining".AsLocale("Joining '{0}'…", name);
    private static LocaleText PublishHeading(string name) => "Worlds.Publish.Heading".AsLocale("Publish · {0}", name);
    private static LocaleText HostAsHeading(string name) => "Worlds.HostAs.Heading".AsLocale("Host as · {0}", name);

    // BUILD

    protected override void BuildContent(UIBuilder builder)
    {
        ResolveDashboard();
        _parts = new BrowserParts
        {
            Regular = _dashboard?.Font.Target,
            Semibold = _dashboard?.FontSemibold.Target ?? _dashboard?.Font.Target,
            Bold = _dashboard?.FontBold.Target ?? _dashboard?.Font.Target,
        };
        if (WorldTemplates.AvailableTemplates.Count > 0)
            _template = WorldTemplates.AvailableTemplates[0];
        _mode = WorldTemplates.DefaultMode(_template);

        var root = builder.Current;
        var column = root.AttachComponent<VerticalLayout>();
        column.Spacing.Value = DashTheme.Gap;
        column.PaddingLeft.Value = DashTheme.GapLarge;
        column.PaddingRight.Value = DashTheme.GapLarge;
        column.PaddingTop.Value = DashTheme.GapLarge;
        column.PaddingBottom.Value = DashTheme.GapLarge;
        column.StretchWidth.Value = true;
        column.StretchHeight.Value = false;

        // no RectTransform on purpose, a layout gathers children by rect so this slot stays out of every layout
        var thumbHost = root.AddSlot("Thumbnails");
        _thumbnails = new ThumbnailCache(this, thumbHost);
        _faces = new PeoplePictureCache(thumbHost.AddSlot("Faces"));

        var body = root.AddSlot("Body");
        body.AttachComponent<RectTransform>();
        var bodyElement = body.AttachComponent<LayoutElement>();
        bodyElement.FlexibleWidth.Value = 1f;
        bodyElement.FlexibleHeight.Value = 1f;
        bodyElement.MinHeight.Value = 200f;
        var split = body.AttachComponent<HorizontalLayout>();
        split.Spacing.Value = DashTheme.GapLarge;
        split.StretchWidth.Value = false;
        split.StretchHeight.Value = true;

        BuildSidebar(body);

        var main = body.AddSlot("Main");
        main.AttachComponent<RectTransform>();
        BrowserParts.Flex(main, 1f, 1f);
        var mainColumn = main.AttachComponent<VerticalLayout>();
        mainColumn.Spacing.Value = DashTheme.Gap;
        mainColumn.StretchWidth.Value = true;
        mainColumn.StretchHeight.Value = false;

        BuildTopRow(main);

        _pagesSlot = main.AddSlot("Pages");
        _pagesSlot.AttachComponent<RectTransform>();
        var pageElement = _pagesSlot.AttachComponent<LayoutElement>();
        pageElement.FlexibleWidth.Value = 1f;
        pageElement.FlexibleHeight.Value = 1f;
        pageElement.MinHeight.Value = 200f;

        _feed = new PublishedFeed(this, OnFeedChanged);
        BuildBrowsePage(_pagesSlot);
        BuildResultsPage(_pagesSlot);
        BuildDetailPage(_pagesSlot);
        BuildCreatePage(_pagesSlot);
        _publishPage = new PublishPage(this, _parts, _thumbnails, () => _feed.Rules, _pagesSlot, MarkDirty);
        _publishPage.Changed = () =>
        {
            _feed.Refresh();
            _dataDirty = true;
        };
        _publishPage.Closed = said =>
        {
            SetStatus(said, DashTheme.TextDim);
            SelectPlace(Place.Mine);
        };
        _hostAsPage = new HostAsPage(this, _parts, _thumbnails, _pagesSlot, MarkDirty);
        _hostAsPage.Hosted = name =>
        {
            SetStatus(HostedWord.WithArgs(name).Resolve(), DashTheme.TextDim);
            SelectPlace(Place.Browse);
        };
        BuildPagerRow(main);

        _joinBar = new JoinBar(_parts, root);
        _joinBar.Cancel = () => JoinFlow.Cancel();
        _joinBar.Dismiss = () => JoinFlow.Dismiss();
        _joinBar.Retry = () =>
        {
            if (JoinFlow.FailedTarget is { } again)
                JoinEntry(again);
        };
        _joinBar.Wait = () =>
        {
            if (JoinFlow.FailedTarget is { } full)
                JoinFlow.WaitForSpace(full);
        };
        _joinBar.StartOwn = StartOwnAfterFailure;
        BuildStatusRow(root);

        SelectPlace(_place);
    }

    private void BuildSidebar(Slot body)
    {
        _sidebar = new FilterSidebar(_parts, body, NewWorldAction.Resolve(), OpenCreate);
        _sidebar.Picked += id => SelectPlace((Place)id);
        _sidebar.AddFilter((int)Place.Browse, BrowsePlace.Resolve());
        _sidebar.AddFilter((int)Place.Search, SearchPlace.Resolve());
        _sidebar.AddFilter((int)Place.Saved, SavedPlace.Resolve());
        _sidebar.AddFilter((int)Place.Recent, RecentPlace.Resolve());
        _sidebar.AddFilter((int)Place.Open, OpenPlace.Resolve());
        _sidebar.AddFilter((int)Place.Mine, MinePlace.Resolve());
    }

    private void BuildTopRow(Slot parent)
    {
        var row = parent.AddSlot("TopRow");
        row.AttachComponent<RectTransform>();
        row.AttachComponent<DrawBatchRoot>();
        BrowserParts.Height(row, DashTheme.ControlHeight);
        var layout = row.AttachComponent<HorizontalLayout>();
        layout.Spacing.Value = DashTheme.Gap;
        layout.StretchWidth.Value = false;
        layout.StretchHeight.Value = false;

        // back control replaces the field on the world page and the sheets, same row so the header keeps its shape
        _backSlot = row.AddSlot("Back");
        _backSlot.AttachComponent<RectTransform>();
        BrowserParts.Height(_backSlot, DashTheme.ControlHeight);
        var backLayout = _backSlot.AttachComponent<HorizontalLayout>();
        backLayout.Spacing.Value = DashTheme.Gap;
        backLayout.StretchWidth.Value = false;
        backLayout.StretchHeight.Value = false;
        var back = Keyed(_parts.AddButton(_backSlot, BackLabel.Resolve(), BackWidth, DashTheme.ControlHeight,
            DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.SurfacePressed, DashTheme.Text,
            BrowserParts.Weight.Semibold, GoBack), BackLabel);
        back.Text.Size.Value = DashTheme.FontBody;
        var nameSlot = _backSlot.AddSlot("Name");
        nameSlot.AttachComponent<RectTransform>();
        BrowserParts.Height(nameSlot, DashTheme.ControlHeight);
        _backName = _parts.Label(nameSlot, string.Empty, DashTheme.FontTitle, DashTheme.Text, BrowserParts.Weight.Bold);
        _backSlot.ActiveSelf.Value = false;

        _querySlot = row.AddSlot("Filter");
        _querySlot.AttachComponent<RectTransform>();
        BrowserParts.Height(_querySlot, DashTheme.ControlHeight);
        _queryPanel = BrowserParts.Panel(_querySlot, DashTheme.Field, DashTheme.RadiusControl, DashTheme.Outline);
        _querySlot.AttachComponent<Button>().Clicked += (_, _) => SetFieldFocus(FieldFocus.Query);
        _queryLabel = _parts.Label(_querySlot, string.Empty, DashTheme.FontBody, DashTheme.TextMuted,
            BrowserParts.Weight.Regular, TextHorizontalAlignment.Left, padLeft: 12f, padRight: 12f);

        // only shown when there's something to clear
        _clearQuery = Keyed(_parts.AddButton(row, ClearLabel.Resolve(), 68f, DashTheme.ControlHeight, DashTheme.Surface,
            DashTheme.SurfaceHover, DashTheme.SurfacePressed, DashTheme.TextDim,
            BrowserParts.Weight.Semibold, ClearQuery), ClearLabel);
        _clearQuery.SetActive(false);

        Keyed(_parts.AddButton(row, RefreshLabel.Resolve(), 92f, DashTheme.ControlHeight, DashTheme.Surface,
            DashTheme.SurfaceHover, DashTheme.SurfacePressed, DashTheme.Text,
            BrowserParts.Weight.Semibold, RefreshRequested), RefreshLabel);

        UpdateQueryLabel();
    }

    private void BuildStatusRow(Slot root)
    {
        _statusRow = root.AddSlot("Status");
        _statusRow.AttachComponent<RectTransform>();
        _statusRow.AttachComponent<DrawBatchRoot>();
        BrowserParts.Height(_statusRow, StatusHeight);
        _statusLabel = _parts.Label(_statusRow, string.Empty, DashTheme.FontSmall, DashTheme.TextDim,
            BrowserParts.Weight.Regular);
        _statusRow.ActiveSelf.Value = false;
    }

    private void SelectPlace(Place place)
    {
        _place = place;
        _sidebar.Select((int)place);
        LeaveDetail();
        _resultsPage = 0;
        _page = place == Place.Browse ? Page.Browse : Page.Results;
        ApplyPageVisibility();
        if (place == Place.Mine)
            _feed.Refresh();
        if (place == Place.Browse)
            AskShelves(force: false);
        if (place == Place.Search)
            _searchAsked = string.Empty;
        _dataDirty = true;
        MarkDirty();
    }

    private void OpenCreate()
    {
        EnsureHostGroups();
        if (_focus == FieldFocus.Query)
            SetFieldFocus(FieldFocus.None);
        LeaveDetail();
        _createForm.Open();
        _page = Page.Create;
        BrowserParts.SetText(_backName, WorldsLocale.CreateTitle.Resolve());
        ApplyPageVisibility();
        MarkDirty();
    }

    private void GoBack()
    {
        if (_page is Page.Browse or Page.Results)
            return;
        LeaveDetail();
        _page = _place == Place.Browse ? Page.Browse : Page.Results;
        ApplyPageVisibility();
        _dataDirty = true;
        MarkDirty();
    }

    private void ApplyPageVisibility()
    {
        BrowserParts.SetActive(_browsePage, _page == Page.Browse);
        BrowserParts.SetActive(_resultsRoot, _page == Page.Results);
        BrowserParts.SetActive(_detailPage, _page == Page.Detail);
        BrowserParts.SetActive(_createPage, _page == Page.Create);
        BrowserParts.SetActive(_publishPage.Root, _page == Page.Publish);
        BrowserParts.SetActive(_hostAsPage.Root, _page == Page.HostAs);
        bool listing = _page is Page.Browse or Page.Results;
        BrowserParts.SetActive(_querySlot, listing);
        BrowserParts.SetActive(_backSlot, !listing);
        _clearQuery.SetActive(listing && _query.Length > 0);
        ApplyResultsHead();
        UpdatePager();
    }

    // SHOW / LIVE UPDATES

    protected override void OnShow()
    {
        base.OnShow();
        Subscribe();
        WorldDirectory.Wake();
        RefreshMyGroups();
        _ = Lumora.Core.AccountEmail.RecheckAsync();
        AskShelves(force: false);
        _dataDirty = true;
    }

    // re-read every time the tab opens so a sign in or group join elsewhere shows without a restart
    // signed out clears it, so the filter shows empty, not a stale list -xlinka
    private void RefreshMyGroups()
    {
        if (!HostForGroups.SignedIn)
        {
            if (_myGroupIds.Count > 0)
            {
                _myGroupIds.Clear();
                _dataDirty = true;
            }
            return;
        }

        if (_myGroupsFetching)
            return;
        _myGroupsFetching = true;
        StartTask(async () =>
        {
            var ids = await HostForGroups.FetchMyGroupIdsAsync();
            await WorldContext.ToWorld();
            _myGroupsFetching = false;
            if (IsDestroyed)
                return;
            _myGroupIds.Clear();
            foreach (var id in ids)
                _myGroupIds.Add(id);
            _dataDirty = true;
        });
    }

    protected override void OnHide()
    {
        base.OnHide();
        SetFieldFocus(FieldFocus.None);
    }

    public override void OnDestroy()
    {
        Unsubscribe();
        _thumbnails?.Clear();
        _faces?.Clear();
        base.OnDestroy();
    }

    private void Subscribe()
    {
        var manager = Manager;
        if (manager != null && !ReferenceEquals(manager, _hookedManager))
        {
            if (_hookedManager != null)
            {
                _hookedManager.WorldAdded -= OnWorldsChanged;
                _hookedManager.WorldRemoved -= OnWorldsChanged;
            }
            manager.WorldAdded += OnWorldsChanged;
            manager.WorldRemoved += OnWorldsChanged;
            _hookedManager = manager;
        }

        var focus = Lumora.Core.Engine.Current?.FocusManager;
        if (focus != null && !ReferenceEquals(focus, _hookedFocus))
        {
            if (_hookedFocus != null)
                _hookedFocus.OnFocusedWorldChanged -= OnFocusedWorldChanged;
            focus.OnFocusedWorldChanged += OnFocusedWorldChanged;
            _hookedFocus = focus;
        }

        if (!_hookedJoin)
        {
            JoinFlow.Changed += OnJoinChanged;
            _hookedJoin = true;
        }
    }

    private void Unsubscribe()
    {
        if (_hookedManager != null)
        {
            _hookedManager.WorldAdded -= OnWorldsChanged;
            _hookedManager.WorldRemoved -= OnWorldsChanged;
            _hookedManager = null;
        }
        if (_hookedFocus != null)
        {
            _hookedFocus.OnFocusedWorldChanged -= OnFocusedWorldChanged;
            _hookedFocus = null;
        }
        if (_hookedJoin)
        {
            JoinFlow.Changed -= OnJoinChanged;
            _hookedJoin = false;
        }
    }

    // handlers only set a flag, the writes happen in OnUpdate on the world thread
    private void OnWorldsChanged(World world) => _dataDirty = true;
    private void OnFocusedWorldChanged(World oldWorld, World newWorld) => _dataDirty = true;
    private void OnJoinChanged() => _dataDirty = true;

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (Slot?.IsActive != true) return;
        _refreshCountdown -= delta;
        if (_refreshCountdown <= 0f)
        {
            // previews, presence and head counts move without any event
            _refreshCountdown = 1f;
            _dataDirty = true;
        }
        int revision = WorldDirectory.Revision;
        if (revision != _seenRevision)
        {
            _seenRevision = revision;
            _revisionAt = DateTime.UtcNow;
            _dataDirty = true;
        }
        if (_faces.Settle())
        {
            _facesLanded++;
            _dataDirty = true;
        }
        TickShelves(delta);
        SweepThumbnails(delta);
        if (_page == Page.Detail)
            FitDetail();
        if (_page == Page.Publish)
            _publishPage.Tick();
        if (_page == Page.HostAs)
            _hostAsPage.Tick();
        if (_page == Page.Create)
            TickCreate();
        if (_page == Page.Browse)
            FitBrowse();
        if (_page == Page.Results)
            FitResults();
        _feed.Tick(delta, _page == Page.Results && _place == Place.Mine);
        TickSearch(delta);
        if (!_dataDirty)
            return;
        _dataDirty = false;
        if (IsDestroyed || Slot == null || !Slot.ActiveSelf.Value)
            return;
        CollectOpenWorlds();
        SyncCounts();
        if (_page == Page.Browse)
            SyncBrowse();
        if (_page == Page.Results)
            SyncResults();
        if (_page == Page.Detail)
            SyncDetail();
        if (_joinBar.Sync(CanStartOwnAfterFailure()))
            _structural = true;
        UpdateStatusLine();
        // NOT MarkDirty() every pass, that's a full canvas rebuild once a second. writes above are equality-gated and
        // dirty only their chunk, a full dirty only for a card added or moved
        if (_structural)
        {
            _structural = false;
            MarkDirty();
        }
    }

    private void RefreshRequested()
    {
        WorldDirectory.Refresh();
        _feed.Refresh();
        AskShelves(force: true);
        _searchAsked = string.Empty;
        _savedAsked = string.Empty;
        if (_page == Page.Detail)
        {
            _sessions.Resort();
            if (_detailKind == DetailKind.Published)
                AskDetailWorld(_detailWorldId, fresh: true);
        }
        _dataDirty = true;
    }

    private void CollectOpenWorlds()
    {
        _openWorlds.Clear();
        _worldsByKey.Clear();
        var manager = Manager;
        if (manager != null)
        {
            var userspace = manager.UserspaceWorld;
            foreach (var world in manager.Worlds)
            {
                if (world == null || world.IsDestroyed || ReferenceEquals(world, userspace))
                    continue;
                if (world.Focus == World.WorldFocus.Overlay || world.Focus == World.WorldFocus.PrivateOverlay)
                    continue;
                _openWorlds.Add(world);
                _worldsByKey[KeyForWorld(world)] = world;
            }
        }
        // prune keys of gone worlds, or the map grows for the life of the dash
        if (_keysByWorld.Count > _openWorlds.Count)
        {
            var stale = new List<World>();
            foreach (var pair in _keysByWorld)
            {
                if (!_openWorlds.Contains(pair.Key))
                    stale.Add(pair.Key);
            }
            for (int i = 0; i < stale.Count; i++)
                _keysByWorld.Remove(stale[i]);
        }
    }

    private string KeyForWorld(World world)
    {
        if (_keysByWorld.TryGetValue(world, out var key))
            return key;
        // World has no id and its name can change, so the card key is a per-object counter kept while the world is open
        key = "open|" + (++_nextWorldKey).ToString();
        _keysByWorld[world] = key;
        return key;
    }

    private string OpenMeta(World world, bool focused)
    {
        var meta = new List<string>(4);
        if (focused)
            meta.Add(CurrentWord.Resolve());
        if (world.State != World.WorldState.Running || world.IsLoading)
            meta.Add(world.LoadStateDescription.Resolve());
        meta.Add(UsersWord(world.GetAllUsers().Count).Resolve());
        meta.Add((world.IsAuthority ? HostingWordShort : GuestWord).Resolve());
        return string.Join(" · ", meta);
    }

    private Action? CloseActionFor(World world)
        => !world.IsDestroyed && !WorldManager.IsLocalHome(world) && FindFallbackWorld(world) != null ? () => CloseWorld(world) : null;

    private bool IsMyGroupWorld(World world)
    {
        if (_myGroupIds.Count == 0)
            return false;
        // via the root slot, never World.Configuration. that attaches on the authority and a joined world would grow
        // a second settings component from being listed, lovely
        var settings = world.RootSlot?.GetComponent<WorldSettings>();
        string id = settings?.HostGroupId.Value ?? string.Empty;
        return id.Length > 0 && _myGroupIds.Contains(id);
    }

    // guests have no session listing of their own, so read the world's session metadata
    private static bool IsMature(World world)
    {
        if (world.Session?.Metadata?.Mature == true)
            return true;
        var settings = world.RootSlot?.GetComponent<WorldSettings>();
        if (settings?.Mature.Value == true)
            return true;
        var id = settings?.PublishedFrom.Value;
        return !string.IsNullOrEmpty(id) && PublishedWorldLookup.Read(id)?.World?.Mature == true;
    }

    private void SyncCounts()
    {
        _sidebar.SetCount((int)Place.Browse, 0);
        _sidebar.SetCount((int)Place.Search, 0);
        int lists = WorldDirectory.Lists.Count;
        _sidebar.SetCount((int)Place.Saved, lists);
        _sidebar.SetCount((int)Place.Recent, WorldDirectory.Recents.Count);
        _sidebar.SetCount((int)Place.Open, _openWorlds.Count);
        _sidebar.SetCount((int)Place.Mine, (int)_feed.CountOf(PublishedFeed.Kind.Mine));
    }

    private void OnFeedChanged() => _dataDirty = true;

    // THUMBNAILS

    private IAssetProvider<TextureAsset>? OfferThumbnail(string key, string? base64, string? url = null)
    {
        _thumbsSeen.Add(key);
        if (!string.IsNullOrEmpty(base64))
            _thumbnails.OfferBase64(key, base64, OnThumbnailReady);
        else if (!string.IsNullOrEmpty(url))
            _thumbnails.OfferUrl(key, url);
        return _thumbnails.Get(key);
    }

    private IAssetProvider<TextureAsset>? OfferHash(string key, string? hash)
    {
        _thumbsSeen.Add(key);
        _thumbnails.OfferHash(key, hash);
        return _thumbnails.Get(key);
    }

    // sessions and worlds come and go all evening, a picture no card asked for in a whole minute is let go
    private const float ThumbSweepEvery = 60f;
    private HashSet<string> _thumbsSeen = new(StringComparer.Ordinal);
    private HashSet<string> _thumbsHeld = new(StringComparer.Ordinal);
    private float _thumbSweep = ThumbSweepEvery;

    private void SweepThumbnails(float delta)
    {
        _thumbSweep -= delta;
        if (_thumbSweep > 0f)
            return;
        _thumbSweep = ThumbSweepEvery;
        foreach (var key in _thumbsHeld)
        {
            if (!_thumbsSeen.Contains(key))
                _thumbnails.Forget(key);
        }
        (_thumbsHeld, _thumbsSeen) = (_thumbsSeen, _thumbsHeld);
        _thumbsSeen.Clear();
    }

    private void OnThumbnailReady()
    {
        _dataDirty = true;
        MarkDirty();
    }

    // ACTIONS

    private void FocusWorld(World world)
    {
        var manager = Manager;
        if (manager == null || world == null || world.IsDestroyed)
            return;
        manager.SwitchToWorld(world);
        SetStatus(Switching(WorldDisplayName(world)).Resolve(), DashTheme.TextDim);
        // focus change applies on the world manager's next update, the FocusManager event refreshes this once it lands
        _dataDirty = true;
    }

    // re-read world state after the confirm, both can move while the dialog is up
    // closing nulls focus with no re-home, focus the fallback BEFORE the bloody destroy -xlinka
    public void CloseWorld(World world)
    {
        if (world == null || world.IsDestroyed || WorldManager.IsLocalHome(world))
            return;

        var fallback = FindFallbackWorld(world);
        string name = WorldDisplayName(world);
        string fallbackName = fallback != null ? WorldDisplayName(fallback) : string.Empty;
        var captured = world;

        ModalHost.Confirm(Slot,
            "Worlds.Close.Title".AsLocale("Close this world?"),
            "Worlds.Close.Message".AsLocale(
                "\"{0}\" closes and anything unsaved in it is gone. You will be moved to \"{1}\".",
                name, fallbackName),
            "Worlds.Close.Confirm".AsLocale("Close World"),
            () => CommitCloseWorld(captured));
    }

    private void CommitCloseWorld(World world)
    {
        var manager = Manager;
        if (world == null || world.IsDestroyed || WorldManager.IsLocalHome(world))
            return;

        // re-read, worlds can close while the dialog is up and the last one must never be closable
        var fallback = FindFallbackWorld(world);
        if (manager == null || fallback == null)
        {
            SetStatus("Worlds.Close.NoFallback"
                .AsLocale("That's your only open world - nowhere to go if it closes.").Resolve(),
                DashTheme.Warning);
            _dataDirty = true;
            return;
        }

        string name = WorldDisplayName(world);
        if (ReferenceEquals(world, manager.FocusedWorld))
            manager.SwitchToWorld(fallback);
        manager.DestroyWorld(world);
        SetStatus("Worlds.Close.Closed".AsLocale("Closed '{0}'.", name).Resolve(), DashTheme.TextDim);
        if (_detailKind == DetailKind.Open)
            GoBack();
        _dataDirty = true;
    }

    // local home first, else any other running world
    private World? FindFallbackWorld(World closing)
    {
        var manager = Manager;
        if (manager == null)
            return null;
        var userspace = manager.UserspaceWorld;
        World? any = null;
        foreach (var world in manager.Worlds)
        {
            if (world == null || world.IsDestroyed || ReferenceEquals(world, closing) || ReferenceEquals(world, userspace))
                continue;
            if (world.Focus == World.WorldFocus.Overlay || world.Focus == World.WorldFocus.PrivateOverlay)
                continue;
            if (world.State != World.WorldState.Running)
                continue;
            if (world.Name == "LocalHome")
                return world;
            any ??= world;
        }
        return any;
    }

    // every join pressed on this screen, the Groups page, friends' rows and invites lands here
    private void JoinEntry(SessionListEntry entry)
    {
        if (entry?.JoinUrl == null)
            return;
        var loader = Lumora.Core.Engine.Current?.WorldLoadingService;
        if (loader != null && loader.IsLoading)
        {
            SetStatus(JoinBusy(loader.CurrentOperation?.WorldName ?? string.Empty).Resolve(), DashTheme.Warning);
            return;
        }
        string name = string.IsNullOrEmpty(entry.Name) ? entry.JoinUrl.Host : entry.Name;
        SetStatus(Joining(name).Resolve(), DashTheme.TextDim);
        JoinFlow.Join(entry);
        _dataDirty = true;
    }

    // one join path for cards, session rows, the Groups page Live pill and friends
    public void JoinListedSession(SessionListEntry entry)
    {
        // build the screen first, the status line may belong to a never-shown screen
        _ = ContentSlot;
        JoinEntry(entry);
    }

    private void JoinFriend(string userId)
    {
        var presence = Lumora.Core.Engine.Current?.Social?.FindFriend(userId)?.Presence;
        FriendJoin.Go(presence, World, _dashboard, message => SetStatus(message, DashTheme.Warning));
    }

    // FILTER FIELD / KEY INPUT

    private void SetFieldFocus(FieldFocus focus)
    {
        _focus = focus;
        BrowserParts.SetColor(_queryPanel?.OutlineColor,
            focus == FieldFocus.Query ? DashTheme.Accent : DashTheme.Outline);
        UpdateQueryLabel();
        UpdateNewWorldNameLabel();
        MarkDirty();
    }

    private void ClearQuery()
    {
        if (_query.Length == 0)
            return;
        _query = string.Empty;
        _resultsPage = 0;
        SetFieldFocus(FieldFocus.None);
        _dataDirty = true;
    }

    private void UpdateQueryLabel()
    {
        if (_queryLabel == null || _queryLabel.IsDestroyed)
            return;
        _clearQuery?.SetActive(_page is Page.Browse or Page.Results && _query.Length > 0);
        bool focused = _focus == FieldFocus.Query;
        if (_query.Length == 0)
        {
            BrowserParts.SetText(_queryLabel, focused ? "|" : QueryHint.Resolve());
            BrowserParts.SetColor(_queryLabel.Color, DashTheme.TextMuted);
        }
        else
        {
            BrowserParts.SetText(_queryLabel, focused ? _query + "|" : _query);
            BrowserParts.SetColor(_queryLabel.Color, DashTheme.Text);
        }
    }

    // typing anywhere but the search itself takes you to it, the front page has no results of its own
    private void QueryChanged()
    {
        _resultsPage = 0;
        if (_place is Place.Browse && _query.Length > 0)
        {
            _place = Place.Search;
            _sidebar.Select((int)Place.Search);
            _page = Page.Results;
            ApplyPageVisibility();
        }
        UpdateQueryLabel();
        _dataDirty = true;
    }

    public bool HasFieldFocus => _focus != FieldFocus.None;
    public string? CopyText => _focus == FieldFocus.Query ? _query : null;
    public Lumora.Core.Input.KeyboardField FocusedField => _focus == FieldFocus.Query
        ? new Lumora.Core.Input.KeyboardField((int)_focus, Lumora.Core.Input.KeyboardFieldKind.Text, _querySlot, _query.Length, QueryMax)
        : default;

    public bool ConsumeChar(char c)
    {
        if (_focus == FieldFocus.None)
            return false;
        if (char.IsControl(c))
            return true;
        if (_focus == FieldFocus.Query)
        {
            if (_query.Length >= QueryMax)
                return true;
            _query += c;
            QueryChanged();
            return true;
        }
        return true;
    }

    public bool ConsumeBackspace()
    {
        if (_focus == FieldFocus.None)
            return false;
        if (_focus == FieldFocus.Query)
        {
            if (_query.Length > 0)
                _query = Lumora.Core.Input.TextElements.RemoveLast(_query);
            QueryChanged();
            return true;
        }
        return true;
    }

    public bool ConsumeEnter()
    {
        if (_focus == FieldFocus.None)
            return false;
        SetFieldFocus(FieldFocus.None);
        return true;
    }

    public bool ConsumeEscape()
    {
        if (_focus == FieldFocus.None)
        {
            // Escape backs out of the world page and the sheets before it falls through to closing the dash
            if (_page is not (Page.Browse or Page.Results))
            {
                GoBack();
                return true;
            }
            return false;
        }
        if (_focus == FieldFocus.Query && _query.Length > 0)
        {
            ClearQuery();
            return true;
        }
        SetFieldFocus(FieldFocus.None);
        return true;
    }

    // STATUS

    // last action result, the join bar owns progress and failures
    private void SetStatus(string text, in color textColor)
    {
        _message = text;
        _messageColor = textColor;
        UpdateStatusLine();

        int token = ++_statusToken;
        World?.RunInSeconds(6f, () =>
        {
            if (IsDestroyed || token != _statusToken)
                return;
            _message = string.Empty;
            UpdateStatusLine();
            MarkDirty();
        });
    }

    private void UpdateStatusLine()
    {
        if (_statusRow == null || _statusRow.IsDestroyed)
            return;
        // the join bar says it louder while it shows
        bool show = _message.Length > 0 && !_joinBar.Shown;
        BrowserParts.SetText(_statusLabel, _message);
        BrowserParts.SetColor(_statusLabel.Color, _messageColor);
        BrowserParts.SetActive(_statusRow, show);
    }

    // HELPERS

    private static string WorldDisplayName(World world) => Lumora.Core.Management.WorldManager.DisplayName(world);

    private static string PrettyTemplate(string template) => WorldsLocale.Template(template).Resolve();

    private static PillButton Keyed(PillButton pill, in LocaleText label)
    {
        LocaleTextRegistry.Bind(pill.Text, in label);
        return pill;
    }

    private static readonly LocaleText ModeHintBuilder = "Worlds.Mode.Hint.Builder".AsLocale("Full editing");
    private static readonly LocaleText ModeHintSocial = "Worlds.Mode.Hint.Social".AsLocale("No editing");
    private static readonly LocaleText ModeHintEvent = "Worlds.Mode.Hint.Event".AsLocale("View only");

    internal static string ModeHint(WorldMode mode) => mode switch
    {
        WorldMode.Builder => ModeHintBuilder.Resolve(),
        WorldMode.Social => ModeHintSocial.Resolve(),
        WorldMode.Event => ModeHintEvent.Resolve(),
        _ => string.Empty,
    };

    private static WorldMode? ModeOf(string? word)
        => Enum.TryParse<WorldMode>(word, ignoreCase: true, out var parsed) ? parsed : null;

    private (Slot Content, ScrollContentSizer Sizer, DashScrollbar Bar, ScrollRect Scroll) ScrollBody(Slot page, float bottom = 0f)
    {
        var viewport = SettingsUI.Fill(page, "Viewport", 0f, bottom, DashScrollbar.Width + DashTheme.Gap, 0f);
        viewport.AttachComponent<Mask>().ShowShape.Value = false;
        var scroll = viewport.AttachComponent<ScrollRect>();
        scroll.ScrollSensitivity.Value = float2.One;
        scroll.RowsActOnRelease.Value = true;
        var content = viewport.AddSlot("Content");
        var contentRect = content.AttachComponent<RectTransform>();
        contentRect.AnchorMin.Value = new float2(0f, 1f);
        contentRect.AnchorMax.Value = float2.One;
        contentRect.OffsetMin.Value = new float2(0f, -100f);
        contentRect.OffsetMax.Value = float2.Zero;
        var sizer = content.AttachComponent<ScrollContentSizer>();
        scroll.Content.Target = contentRect;
        var bar = DashScrollbar.OnRightEdge(page, 0f, 0f, bottom);
        bar.Bind(scroll, SettingsUI.Rect(viewport), contentRect, MarkDirty);
        var column = content.AttachComponent<VerticalLayout>();
        column.Spacing.Value = DashTheme.GapLarge;
        column.PaddingRight.Value = 2f;
        column.StretchWidth.Value = true;
        column.StretchHeight.Value = false;
        return (content, sizer, bar, scroll);
    }
}
