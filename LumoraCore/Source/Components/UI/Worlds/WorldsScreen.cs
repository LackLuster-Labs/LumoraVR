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
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
public sealed class WorldsScreen : WidgetScreen, IDashboardKeyInput
{
    private const float StatusHeight = 20f;
    private const float ScrollbarWidth = 10f;
    private const float EmptyRowHeight = 40f;
    private const float BackWidth = 84f;
    private const float SectionHeaderHeight = 24f;
    private const float HeroWidth = 380f;
    private const float HeroHeight = 214f;
    private const float TemplateCardWidth = 210f;
    private const float TemplateCardHeight = 126f;
    private const float FormLabelHeight = 18f;
    private const float FormGroupHeight = FormLabelHeight + 6f + DashTheme.ControlHeight;
    private const float PillGap = 6f;
    private const float PagerHeight = 24f;
    private const int GridPageSize = 12;
    private const int MaxResults = 240;
    private const float HostPillWidth = 200f;

    // fresh viewport sits at the RectTransform default 100x100 until a layout pass and sizing a scrollbar off that
    // gives a bollocks range. same sentinel as the other scrolling screens
    private const float LaidOutViewportFloor = 100f;

    // rail order top to bottom, Everything is the landing filter. append only, values are the sidebars int ids and a
    // saved selection would point somewhere else
    private enum Filter { Everything, Open, Hosting, Lan, Internet, Builder, Social, Event, Group, Friends, Published, Featured, Mine }

    private enum Page { Grid, Detail, Create, Publish, HostAs }

    private enum DetailKind { None, Live, Open, Published }

    // with more than one text field the keyboard focus has to be explicit, None takes no input
    private enum FieldFocus { None, Query }

    private const int QueryMax = 48;

    private BrowserParts _parts = null!;
    private ThumbnailCache _thumbnails = null!;
    private FilterSidebar _sidebar = null!;

    private Filter _filter = Filter.Everything;
    private Page _page = Page.Grid;
    private FieldFocus _focus = FieldFocus.None;
    private string _query = string.Empty;

    // chrome, built once
    private Slot _backSlot = null!;
    private Text _backName = null!;
    private Slot _querySlot = null!;
    private RoundedPanel _queryPanel = null!;
    private Text _queryLabel = null!;
    private PillButton _clearQuery = null!;
    private Slot _browsePage = null!;
    private Slot _detailPage = null!;
    private Slot _createPage = null!;
    private PublishPage _publishPage = null!;
    private HostAsPage _hostAsPage = null!;
    private PublishedFeed _feed = null!;
    private Slot _tagRow = null!;
    private Slot _tagCards = null!;
    private RectTransform _tagCardsRect = null!;
    private readonly List<(string Tag, PillButton Pill)> _tagPills = new();
    private readonly HashSet<string> _pickedTags = new(StringComparer.Ordinal);
    private string _tagsBuiltFor = string.Empty;
    private string _feedQuery = string.Empty;
    private DashScrollbar? _createScrollbar;
    private ScrollContentSizer? _createSizer;
    private float _createWidth;
    private Text? _modeHint;
    private Text _statusLabel = null!;
    private Slot _pagerRow = null!;
    private Text _pagerCount = null!;
    private Text _pagerPage = null!;
    private PillButton _pagerPrev = null!;
    private PillButton _pagerNext = null!;
    private int _gridPage;
    private int _matchCount;
    private bool _capped;
    private Slot _statusRow = null!;

    private ScrollRect _scroll = null!;
    private RectTransform _viewportRect = null!;
    private Slot _contentSlot = null!;
    private RectTransform _contentRect = null!;
    private Slot _grid = null!;
    private Slot _emptySlot = null!;
    private Text _emptyText = null!;
    private Slot _scrollTrack = null!;
    private RectTransform _scrollHandle = null!;
    private float _handlePressY;
    private float _handlePressScroll;
    private float _handleTarget;
    private bool _handleDragging;
    private int _scrollHandleRetries;
    private float _gridHeight;

    private ArtBlock _heroArt = null!;
    private Slot _detailContent = null!;
    private Slot _heroFrame = null!;
    private Slot _detailInfo = null!;
    private Slot _detailDescriptionRow = null!;
    private ScrollContentSizer _detailSizer = null!;
    private DashScrollbar _detailScrollbar = null!;
    private WorldDetailPeople _detailPeople = null!;
    private WorldDetailFriends _detailFriends = null!;
    private bool _detailPicked;
    private float _detailWidth;
    private float _refreshCountdown;
    private Text _detailDescription = null!;
    private Text _detailFacts = null!;
    private Chip _detailMatureChip = null!;
    private Chip _detailModeChip = null!;
    private Chip _detailSourceChip = null!;
    private Chip _detailUsersChip = null!;
    private PillButton _detailPrimary = null!;
    private PillButton _detailSecondary = null!;
    private PillButton _detailOrb = null!;
    private PillButton _detailPortal = null!;
    private Text _detailLinkHint = null!;
    private Slot _detailLinkHintRow = null!;
    private Text _sessionsHeader = null!;
    private Slot _sessionsHeaderSlot = null!;
    private SessionStrip _strip = null!;
    private PillButton _detailHost = null!;
    private PillButton _detailManage = null!;
    private PillButton _detailReport = null!;
    private PillButton _detailPublish = null!;
    private Slot _detailTagsRow = null!;
    private Text _detailTags = null!;
    private WorldReportForm _reportForm = null!;
    private PublishedWorldInfo? _detailWorld;
    private string? _detailRefusal;
    private int _detailTicket;
    private bool _hosting;
    private Action? _primaryAction;
    private Action? _secondaryAction;
    private Action? _orbAction;
    private Action? _portalAction;
    private DetailKind _detailKind;
    private string _detailKey = string.Empty;

    private static readonly LocaleText FriendsFilterLabel = "Worlds.Filter.Friends".AsLocale("Friends");
    private static readonly LocaleText FriendsSignedOut =
        "Worlds.Friends.SignedOut".AsLocale("Sign in to see where your friends are");
    private static readonly LocaleText FriendsEmpty =
        "Worlds.Friends.Empty".AsLocale("None of your friends is in a world you can see right now.");
    private static readonly LocaleText GroupsFilterLabel = "Worlds.Filter.Groups".AsLocale("Groups");
    private static readonly LocaleText GroupsSignedOut =
        "Worlds.Groups.SignedOut".AsLocale("Sign in to see your groups' worlds");
    private static readonly LocaleText GroupsEmpty =
        "Worlds.Groups.Empty".AsLocale("None of your groups is hosting a world right now.");
    private static readonly LocaleText PublishedFilterLabel = "Worlds.Filter.Published".AsLocale("Published");
    private static readonly LocaleText FeaturedFilterLabel = "Worlds.Filter.Featured".AsLocale("Featured");
    private static readonly LocaleText MineFilterLabel = "Worlds.Filter.Mine".AsLocale("My Worlds");
    private static readonly LocaleText TagsAll = "Worlds.Tags.All".AsLocale("All");
    private static readonly LocaleText PublishedEmpty = "Worlds.Published.Empty".AsLocale("Nobody has published a world yet.");
    private static readonly LocaleText PublishedEmptyTagged = "Worlds.Published.EmptyTagged".AsLocale("No published world has those tags.");
    private static readonly LocaleText FeaturedEmpty = "Worlds.Featured.Empty".AsLocale("Nothing is featured right now.");
    private static readonly LocaleText MineEmpty = "Worlds.Mine.Empty".AsLocale("You haven't published anything yet. Open a saved world in your inventory and press Publish.");
    private static readonly LocaleText MineSignedOut = "Worlds.Mine.SignedOut".AsLocale("Sign in to see the worlds you have published.");
    private static readonly LocaleText FeedLoading = "Worlds.Published.Loading".AsLocale("Looking…");
    private static readonly LocaleText CardBy = "Worlds.Published.By".AsLocale("by {0}");
    private static readonly LocaleText CardHere = "Worlds.Published.Here".AsLocale("{0} here");
    private static readonly LocaleText BadgeFeatured = "Worlds.Published.Badge.Featured".AsLocale("Featured");
    private static readonly LocaleText BadgeHidden = "Worlds.Published.Badge.Hidden".AsLocale("Hidden");
    private static readonly LocaleText DetailSource = "Worlds.Published.Source".AsLocale("Published");
    private static readonly LocaleText DetailBy = "Worlds.Published.Detail.By".AsLocale("By {0}");
    private static readonly LocaleText DetailVersion = "Worlds.Published.Detail.Version".AsLocale("version {0}");
    private static readonly LocaleText DetailSessions = "Worlds.Published.Detail.Sessions".AsLocale("{0} live");
    private static readonly LocaleText DetailNobody = "Worlds.Published.Detail.Nobody".AsLocale("Nobody is here right now. Host it and they can join you.");
    private static readonly LocaleText DetailLoading = "Worlds.Published.Detail.Loading".AsLocale("Loading this world…");
    private static readonly LocaleText DetailHiddenBy = "Worlds.Published.Detail.Hidden".AsLocale("Hidden by staff: {0}");
    private static readonly LocaleText ActionJoin = "Worlds.Published.Join".AsLocale("Join");
    private static readonly LocaleText ActionFull = "Worlds.Published.Full".AsLocale("Full");
    private static readonly LocaleText ActionFocus = "Worlds.Published.Focus".AsLocale("Focus");
    private static readonly LocaleText ActionHost = "Worlds.Published.Host".AsLocale("Host it");
    private static readonly LocaleText ActionHostOwn = "Worlds.Published.HostOwn".AsLocale("Host your own");
    private static readonly LocaleText ActionManage = "Worlds.Published.Manage".AsLocale("Manage");
    private static readonly LocaleText ActionPublish = "Worlds.Published.Publish".AsLocale("Publish");
    private static readonly LocaleText HostingWord = "Worlds.Published.Hosting".AsLocale("Opening '{0}'…");
    private static readonly LocaleText HostedWord = "Worlds.Published.Hosted".AsLocale("Now hosting '{0}'.");
    private static readonly LocaleText JoinFailedWord = "Worlds.Join.Failed".AsLocale("Couldn't join '{0}': {1}");
    private static readonly LocaleText NewWorldAction = "Worlds.Sidebar.NewWorld".AsLocale("+ New World");
    private static readonly LocaleText EverythingFilterLabel = "Worlds.Filter.Everything".AsLocale("Everything");
    private static readonly LocaleText OpenFilterLabel = "Worlds.Filter.Open".AsLocale("Open");
    private static readonly LocaleText HostingFilterLabel = "Worlds.Filter.Hosting".AsLocale("Hosting");
    private static readonly LocaleText LanFilterLabel = "Worlds.Filter.Lan".AsLocale("LAN");
    private static readonly LocaleText InternetFilterLabel = "Worlds.Filter.Internet".AsLocale("Internet");
    private static readonly LocaleText BackLabel = "Worlds.Back".AsLocale("‹ Back");
    private static readonly LocaleText ClearLabel = "Worlds.Query.Clear".AsLocale("Clear");
    private static readonly LocaleText RefreshLabel = "Worlds.Refresh".AsLocale("Refresh");
    private static readonly LocaleText QueryHint = "Worlds.Query.Hint".AsLocale("Filter worlds");
    private static readonly LocaleText GetOrbLabel = "Worlds.Detail.GetOrb".AsLocale("Get orb");
    private static readonly LocaleText DropPortalLabel = "Worlds.Orb.Menu.Portal".AsLocale("Drop portal");
    private static readonly LocaleText CurrentWord = "Worlds.Current".AsLocale("Current");
    private static readonly LocaleText LoadingWord = "Worlds.Open.Loading".AsLocale("Loading");
    private static readonly LocaleText HostingWordShort = "Session.Hosting".AsLocale("Hosting");
    private static readonly LocaleText GuestWord = "Session.Guest".AsLocale("Guest");
    private static readonly LocaleText UnnamedWorld = "Worlds.Session.UnnamedWorld".AsLocale("(unnamed world)");
    private static readonly LocaleText YouAreHere = "Worlds.Detail.YouAreHere".AsLocale("You are here");
    private static readonly LocaleText OpenFact = "Worlds.Detail.Open".AsLocale("Open");
    private static readonly LocaleText NoHostName = "Worlds.Detail.NoHostName".AsLocale("No host name announced.");
    private static readonly LocaleText NoLongerHosted = "Worlds.Detail.NoLongerHosted".AsLocale("This world is no longer being hosted.");
    private static readonly LocaleText NothingToLink = "Worlds.Link.Nothing".AsLocale("Nothing to link to.");
    private static readonly LocaleText ThatWorld = "Worlds.Link.ThatWorld".AsLocale("that world");
    private static readonly LocaleText LinkRefused = "Worlds.Link.Refused".AsLocale("refused");
    private static readonly LocaleText CreateHint = "Worlds.Create.Hint".AsLocale("Pick a template, name it, then create and host.");
    private static readonly LocaleText CreateName = "Worlds.Publish.Name".AsLocale("NAME");
    private static readonly LocaleText CreateMaxUsers = "Worlds.HostAs.Max".AsLocale("MAX USERS");
    private static readonly LocaleText EmptyNoManager = "Worlds.Empty.NoManager".AsLocale("The world manager isn't up yet.");
    private static readonly LocaleText EmptyOpen = "Worlds.Empty.Open".AsLocale("No worlds open. Host one with + New World.");
    private static readonly LocaleText EmptyHosting = "Worlds.Empty.Hosting".AsLocale("You aren't hosting anything. + New World starts a session.");
    private static readonly LocaleText EmptyNoSessionMatch = "Worlds.Empty.NoSessionMatch".AsLocale("No session matches the filter.");
    private static readonly LocaleText EmptyNoSessions = "Worlds.Empty.NoSessions".AsLocale("No sessions found.");
    private static readonly LocaleText EmptyScanningLan = "Worlds.Empty.ScanningLan".AsLocale("Scanning the local network. Session directory unreachable.");
    private static readonly LocaleText EmptyScanning = "Worlds.Empty.Scanning".AsLocale("Scanning the local network and the session directory…");

    private static LocaleText EmptyNoMatch(string query) => "Worlds.Empty.NoMatch".AsLocale("Nothing here matches \"{0}\".", query);

    private static LocaleText EmptyMode(string filter)
        => "Worlds.Empty.Mode".AsLocale(
            "{0, select, Builder {No builder world open, and nobody is hosting one.} Social {No social world open, and nobody is hosting one.} other {No event world open, and nobody is hosting one.}}",
            filter);

    private static LocaleText UsersWord(int count) => "Worlds.Card.Users".AsLocale("{0, plural, one {# user} other {# users}}", count);
    private static LocaleText SessionsWord(int count) => "Worlds.Card.Sessions".AsLocale("{0, plural, one {# session} other {# sessions}}", count);

    private static LocaleText UsersAndSessions(int users, int sessions)
        => "Worlds.Card.UsersSessions".AsLocale("{0, plural, one {# user} other {# users}} · {1, plural, one {# session} other {# sessions}}", users, sessions);

    private static LocaleText SessionsHeading(int count) => "Worlds.Detail.SessionsCount".AsLocale("SESSIONS · {0}", count);
    private static LocaleText PagerCapped(int first, int last, int held, int found)
        => "Worlds.Pager.Capped".AsLocale("{0}-{1} of the first {2} ({3} found)", first, last, held, found);
    private static LocaleText PagerRange(int first, int last, int held) => "Worlds.Pager.Range".AsLocale("{0}-{1} of {2}", first, last, held);
    private static LocaleText HostedBy(string hosts) => "Worlds.Detail.HostedBy".AsLocale("Hosted by {0}", hosts);
    private static LocaleText LinkHint(string reason) => "Worlds.Link.Hint".AsLocale("Orb and portal: {0}", reason);

    private static LocaleText LinkPlaced(string what, in LocaleText label)
        => "Worlds.Link.Placed".AsLocale("{0, select, orb {Orb} other {Portal}} for '{1}' is in front of you.", what, label);

    private static LocaleText LinkFailed(string what, in LocaleText reason)
        => "Worlds.Link.Failed".AsLocale("Couldn't place that {0, select, orb {orb} other {portal}}: {1}.", what, reason);

    private static LocaleText Switching(string name) => "Worlds.Switching".AsLocale("Switching to '{0}'…", name);
    private static LocaleText JoinBusy(string name) => "Worlds.Join.Busy".AsLocale("Already joining '{0}' - one at a time.", name);
    private static LocaleText Joining(string name) => "Worlds.Join.Joining".AsLocale("Joining '{0}'…", name);

    private static LocaleText JoinProgress(string name, string status, int percent)
        => "Worlds.Join.Progress".AsLocale("Joining '{0}' - {1} ({2}%)", name, status, percent);

    private static LocaleText NameHint(string name) => "Worlds.Create.NameHint".AsLocale("World name (defaults to \"{0}\")", name);
    private static LocaleText PublishHeading(string name) => "Worlds.Publish.Heading".AsLocale("Publish · {0}", name);
    private static LocaleText HostAsHeading(string name) => "Worlds.HostAs.Heading".AsLocale("Host as · {0}", name);

    private WorldLoadingOperation? _failureShown;

    // follow the accounts default access when it changes but retain form overrides until then - xlinka
    private string _template = "LocalHome";
    private WorldMode _mode = WorldMode.Builder;
    private World.WorldAccessLevel _access = EngineSettings.DefaultJoinLevel;
    private World.WorldAccessLevel _accessDefault = EngineSettings.DefaultJoinLevel;
    private int _maxUsers = 16;

    // HOST FOR
    private readonly List<HostGroupOption> _hostGroups = new();
    private int _hostGroupIndex;
    private bool _groupMembersOnly = true;
    private bool _hostGroupsFetching;
    private bool _hostGroupsLoaded;
    private Slot _hostForRow = null!;
    private PillButton _hostForPill = null!;
    private Slot _accessGroupSlot = null!;
    private Slot _groupAccessSlot = null!;
    private readonly List<(bool membersOnly, PillButton pill)> _groupAccessPills = new();

    // local user's groups, for the Groups filter. read on show, never written by a session
    private readonly HashSet<string> _myGroupIds = new(StringComparer.Ordinal);
    private bool _myGroupsFetching;
    private readonly Dictionary<string, WorldCard> _templateCards = new(StringComparer.Ordinal);
    private readonly List<(WorldMode mode, PillButton pill)> _modePills = new();
    private readonly List<(World.WorldAccessLevel level, PillButton pill)> _accessPills = new();
    private TextInput _newWorldNameInput = null!;
    private MatureSwitchRow _createMature = null!;
    private Text _createStatus = null!;

    // reused not reallocated, this runs once a second
    private readonly List<World> _openWorlds = new();
    private readonly List<SessionListEntry> _sessions = new();
    private readonly List<WorldGroup> _groups = new();
    private readonly Dictionary<string, WorldGroup> _groupsByKey = new(StringComparer.Ordinal);
    private readonly Dictionary<string, World> _worldsByKey = new(StringComparer.Ordinal);
    private readonly Dictionary<World, string> _keysByWorld = new();
    private int _nextWorldKey;

    private readonly Dictionary<string, WorldCard> _cards = new(StringComparer.Ordinal);
    private readonly List<CardData> _scratch = new();
    private readonly List<string> _order = new();
    private readonly List<string> _dead = new();

    private readonly WorldFriends _friends = new();
    private readonly List<FriendInfo> _friendScratch = new();
    private readonly List<FriendInfo> _elsewhereShown = new();
    private readonly List<CardData> _pinScratch = new();
    private PeoplePictureCache _faces = null!;
    private int _facesLanded;
    private FriendElsewhereBand _elsewhere = null!;
    private float _elsewhereHeight;
    private ISocialService? _hookedSocial;

    private bool _dataDirty = true;
    private bool _structural;
    private int _statusToken;
    private string _message = string.Empty;
    private color _messageColor = DashTheme.TextDim;

    private Management.WorldManager? _hookedManager;
    private SessionBrowser? _hookedBrowser;
    private FocusManager? _hookedFocus;
    private Management.WorldLoadingService? _hookedLoader;

    private static Management.WorldManager? Manager => Lumora.Core.Engine.Current?.WorldManager;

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

        // no RectTransform on purpose, a layout gathers children by rect so this slot stays out of the WrapLayout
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
        BuildTagRow(main);

        var pages = main.AddSlot("Pages");
        pages.AttachComponent<RectTransform>();
        var pageElement = pages.AttachComponent<LayoutElement>();
        pageElement.FlexibleWidth.Value = 1f;
        pageElement.FlexibleHeight.Value = 1f;
        pageElement.MinHeight.Value = 200f;

        BuildBrowsePage(pages);
        BuildDetailPage(pages);
        BuildCreatePage(pages);
        _feed = new PublishedFeed(this, OnFeedChanged);
        _publishPage = new PublishPage(this, _parts, _thumbnails, () => _feed.Rules, pages, MarkDirty);
        _publishPage.Changed = () =>
        {
            _feed.Refresh();
            _dataDirty = true;
        };
        _publishPage.Closed = said =>
        {
            SetStatus(said, DashTheme.TextDim);
            SelectFilter(Filter.Mine);
        };
        _hostAsPage = new HostAsPage(this, _parts, _thumbnails, pages, MarkDirty);
        _hostAsPage.Hosted = name =>
        {
            SetStatus(HostedWord.WithArgs(name).Resolve(), DashTheme.TextDim);
            SelectFilter(Filter.Open);
        };
        BuildPagerRow(main);
        BuildStatusRow(root);

        SelectFilter(_filter);
    }

    private void BuildSidebar(Slot body)
    {
        _sidebar = new FilterSidebar(_parts, body, NewWorldAction.Resolve(), OpenCreate);
        _sidebar.Picked += id => SelectFilter((Filter)id);
        _sidebar.AddFilter((int)Filter.Everything, EverythingFilterLabel.Resolve());
        _sidebar.AddFilter((int)Filter.Friends, FriendsFilterLabel.Resolve());
        _sidebar.AddFilter((int)Filter.Published, PublishedFilterLabel.Resolve());
        _sidebar.AddFilter((int)Filter.Featured, FeaturedFilterLabel.Resolve());
        _sidebar.AddFilter((int)Filter.Mine, MineFilterLabel.Resolve());
        _sidebar.AddFilter((int)Filter.Open, OpenFilterLabel.Resolve());
        _sidebar.AddFilter((int)Filter.Hosting, HostingFilterLabel.Resolve());
        _sidebar.AddFilter((int)Filter.Lan, LanFilterLabel.Resolve());
        _sidebar.AddFilter((int)Filter.Internet, InternetFilterLabel.Resolve());
        _sidebar.AddFilter((int)Filter.Group, GroupsFilterLabel.Resolve());
        _sidebar.AddFilter((int)Filter.Builder, WorldsLocale.ModeBuilder.Resolve());
        _sidebar.AddFilter((int)Filter.Social, WorldsLocale.ModeSocial.Resolve());
        _sidebar.AddFilter((int)Filter.Event, WorldsLocale.ModeEvent.Resolve());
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

        // back control replaces the field on the detail and create pages, same row so the header keeps its shape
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
        _backName = _parts.Label(nameSlot, string.Empty, DashTheme.FontTitle, DashTheme.Text,
            BrowserParts.Weight.Bold);
        _backSlot.ActiveSelf.Value = false;

        _querySlot = row.AddSlot("Filter");
        _querySlot.AttachComponent<RectTransform>();
        BrowserParts.Height(_querySlot, DashTheme.ControlHeight);
        _queryPanel = BrowserParts.Panel(_querySlot, DashTheme.Field, DashTheme.RadiusControl,
            DashTheme.Outline);
        _querySlot.AttachComponent<Button>().Clicked += (_, _) => SetFieldFocus(FieldFocus.Query);
        _queryLabel = _parts.Label(_querySlot, string.Empty, DashTheme.FontBody, DashTheme.TextMuted,
            BrowserParts.Weight.Regular, TextHorizontalAlignment.Left, padLeft: 12f, padRight: 12f);

        // only shown when there's something to clear, a permanent Clear beside an empty field does nothing most of the time
        _clearQuery = Keyed(_parts.AddButton(row, ClearLabel.Resolve(), 68f, DashTheme.ControlHeight, DashTheme.Surface,
            DashTheme.SurfaceHover, DashTheme.SurfacePressed, DashTheme.TextDim,
            BrowserParts.Weight.Semibold, ClearQuery), ClearLabel);
        _clearQuery.SetActive(false);

        Keyed(_parts.AddButton(row, RefreshLabel.Resolve(), 92f, DashTheme.ControlHeight, DashTheme.Surface,
            DashTheme.SurfaceHover, DashTheme.SurfacePressed, DashTheme.Text,
            BrowserParts.Weight.Semibold, RefreshRequested), RefreshLabel);

        UpdateQueryLabel();
    }

    // tags to narrow Published, the strip scrolls sideways when it runs out of width
    private void BuildTagRow(Slot parent)
    {
        _tagRow = parent.AddSlot("Tags");
        _tagRow.AttachComponent<RectTransform>();
        BrowserParts.Height(_tagRow, DashTheme.ChipHeight + 6f);
        _tagRow.AttachComponent<Mask>().ShowShape.Value = false;
        var scroll = _tagRow.AttachComponent<ScrollRect>();
        scroll.RowsActOnRelease.Value = true;
        scroll.WheelScrollsHorizontal.Value = true;
        scroll.ScrollSensitivity.Value = new float2(1f, 4f);
        _tagCards = _tagRow.AddSlot("Pills");
        _tagCardsRect = _tagCards.AttachComponent<RectTransform>();
        _tagCardsRect.AnchorMin.Value = float2.Zero;
        _tagCardsRect.AnchorMax.Value = new float2(0f, 1f);
        _tagCardsRect.OffsetMin.Value = float2.Zero;
        _tagCardsRect.OffsetMax.Value = float2.Zero;
        var row = _tagCards.AttachComponent<HorizontalLayout>();
        row.Spacing.Value = PillGap;
        row.StretchWidth.Value = false;
        row.StretchHeight.Value = true;
        scroll.Content.Target = _tagCardsRect;
        _tagRow.ActiveSelf.Value = false;
    }

    private void EnsureTagPills()
    {
        var rules = _feed.Rules;
        if (rules == null)
            return;
        string key = string.Join(',', rules.Categories);
        if (key == _tagsBuiltFor)
            return;
        _tagsBuiltFor = key;
        foreach (var (_, pill) in _tagPills)
            pill.Root.Destroy();
        _tagPills.Clear();
        float total = 0f;
        void Add(string tag, string label, Action act)
        {
            float width = MathF.Max(56f, label.Length * 6.6f + 22f);
            var pill = _parts.AddButton(_tagCards, label, width, DashTheme.ChipHeight + 6f, DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.SurfacePressed,
                DashTheme.TextDim, BrowserParts.Weight.Semibold, act);
            _tagPills.Add((tag, pill));
            total += width + PillGap;
        }
        Add(string.Empty, TagsAll.Resolve(), () =>
        {
            _pickedTags.Clear();
            OnTagsChanged();
        });
        foreach (var category in rules.Categories)
        {
            string captured = category;
            Add(category, WorldTagWords.Label(category), () =>
            {
                if (!_pickedTags.Remove(captured))
                    _pickedTags.Add(captured);
                OnTagsChanged();
            });
        }
        _tagCardsRect.OffsetMax.Value = new float2(total, 0f);
        PaintTagPills();
        _structural = true;
    }

    private void OnTagsChanged()
    {
        _gridPage = 0;
        PaintTagPills();
        _dataDirty = true;
        MarkDirty();
    }

    private void PaintTagPills()
    {
        foreach (var (tag, pill) in _tagPills)
            PaintSelectable(pill, tag.Length == 0 ? _pickedTags.Count == 0 : _pickedTags.Contains(tag));
    }

    private void BuildBrowsePage(Slot pages)
    {
        _browsePage = BrowserParts.Child(pages, "Browse");
        var layout = _browsePage.AttachComponent<HorizontalLayout>();
        layout.Spacing.Value = 6f;
        layout.StretchWidth.Value = false;
        layout.StretchHeight.Value = true;

        var viewport = _browsePage.AddSlot("Viewport");
        _viewportRect = viewport.AttachComponent<RectTransform>();
        BrowserParts.Flex(viewport, 1f, 1f);
        // canvas skips a mask slot's own graphics unless ShowShape is set. nothing to show, the panel behind is
        // the background
        viewport.AttachComponent<Mask>().ShowShape.Value = false;
        _scroll = viewport.AttachComponent<ScrollRect>();
        _scroll.ScrollSensitivity.Value = new float2(1f, 1f);
        // a world card swaps the grid for its detail page
        _scroll.RowsActOnRelease.Value = true;
        _scroll.ScrollChanged += (_, _) => UpdateScrollHandle();

        _contentSlot = viewport.AddSlot("Content");
        _contentRect = _contentSlot.AttachComponent<RectTransform>();
        // no DrawBatchRoot on purpose, ScrollRect.EnsureScrollSetup attaches the content chunk and flags it
        // ScrollContent so render-offset scrolling slides it as a unit. one owner
        // top-pinned full-width strip, SetContentHeight writes its HEIGHT from the card count
        _contentRect.AnchorMin.Value = new float2(0f, 1f);
        _contentRect.AnchorMax.Value = new float2(1f, 1f);
        _contentRect.OffsetMin.Value = new float2(0f, -200f);
        _contentRect.OffsetMax.Value = float2.Zero;
        var contentLayout = _contentSlot.AttachComponent<VerticalLayout>();
        contentLayout.Spacing.Value = DashTheme.GapLarge;
        contentLayout.PaddingRight.Value = 2f;
        contentLayout.StretchWidth.Value = true;
        contentLayout.StretchHeight.Value = false;
        _scroll.Content.Target = _contentRect;

        _elsewhere = new FriendElsewhereBand(_parts, _contentSlot, _faces) { Join = JoinFriend };

        _grid = _contentSlot.AddSlot("Grid");
        _grid.AttachComponent<RectTransform>();
        BrowserParts.Height(_grid, WorldCard.DefaultHeight);
        var grid = _grid.AttachComponent<WrapLayout>();
        grid.Spacing.Value = DashTheme.GapLarge;
        grid.LineSpacing.Value = DashTheme.GapLarge;
        grid.RowAlignment.Value = LayoutAlignment.Start;

        _emptySlot = _contentSlot.AddSlot("Empty");
        _emptySlot.AttachComponent<RectTransform>();
        BrowserParts.Height(_emptySlot, EmptyRowHeight);
        _emptyText = _parts.Label(_emptySlot, string.Empty, DashTheme.FontBody, DashTheme.TextMuted,
            BrowserParts.Weight.Regular);

        BuildScrollbar(_browsePage);
    }

    private void BuildScrollbar(Slot area)
    {
        _scrollTrack = area.AddSlot("Scrollbar");
        _scrollTrack.AttachComponent<RectTransform>();
        // own chunk, the handle rect changes every scroll frame and without a chunk boundary that escalates to a full
        // bloody canvas rebuild
        _scrollTrack.AttachComponent<DrawBatchRoot>();
        var element = _scrollTrack.AttachComponent<LayoutElement>();
        element.MinWidth.Value = ScrollbarWidth;
        element.PreferredWidth.Value = ScrollbarWidth;
        element.FlexibleWidth.Value = 0f;
        element.FlexibleHeight.Value = 1f;
        BrowserParts.Panel(_scrollTrack, DashTheme.Field, ScrollbarWidth * 0.5f);

        var handle = _scrollTrack.AddSlot("Handle");
        _scrollHandle = handle.AttachComponent<RectTransform>();
        _scrollHandle.AnchorMin.Value = new float2(0f, 1f);
        _scrollHandle.AnchorMax.Value = new float2(1f, 1f);
        _scrollHandle.OffsetMin.Value = new float2(0f, -60f);
        _scrollHandle.OffsetMax.Value = float2.Zero;
        var handlePanel = BrowserParts.Panel(handle, DashTheme.TextMuted, ScrollbarWidth * 0.5f);

        var interaction = DashScrollbar.CreateHandleInteraction(handle, handlePanel.Color);
        interaction.Pressed += OnHandlePress;
        interaction.Dragged += OnHandleDrag;
        interaction.Released += OnHandleRelease;
    }

    private void BuildDetailPage(Slot pages)
    {
        _detailPage = BrowserParts.Child(pages, "Detail");
        var viewport = SettingsUI.Fill(_detailPage, "Viewport", 0f, 0f, DashScrollbar.Width + DashTheme.Gap, 0f);
        viewport.AttachComponent<Mask>().ShowShape.Value = false;
        var scroll = viewport.AttachComponent<ScrollRect>();
        scroll.ScrollSensitivity.Value = float2.One;
        _detailContent = viewport.AddSlot("Content");
        var contentRect = _detailContent.AttachComponent<RectTransform>();
        contentRect.AnchorMin.Value = new float2(0f, 1f);
        contentRect.AnchorMax.Value = float2.One;
        contentRect.OffsetMin.Value = new float2(0f, -100f);
        contentRect.OffsetMax.Value = float2.Zero;
        _detailSizer = _detailContent.AttachComponent<ScrollContentSizer>();
        scroll.Content.Target = contentRect;
        _detailScrollbar = DashScrollbar.OnRightEdge(_detailPage, 0f, 0f, 0f);
        _detailScrollbar.Bind(scroll, SettingsUI.Rect(viewport), contentRect, MarkDirty);
        var column = _detailContent.AttachComponent<VerticalLayout>();
        column.Spacing.Value = DashTheme.GapLarge;
        column.StretchWidth.Value = true;
        column.StretchHeight.Value = false;

        _detailFriends = new WorldDetailFriends(_parts, _detailContent, _faces);

        var heroRow = _detailContent.AddSlot("Hero");
        heroRow.AttachComponent<RectTransform>();
        var heroLayout = heroRow.AttachComponent<WrapLayout>();
        heroLayout.Spacing.Value = DashTheme.GapLarge;
        heroLayout.LineSpacing.Value = DashTheme.GapLarge;
        heroLayout.RowAlignment.Value = LayoutAlignment.Start;

        var heroFrame = heroRow.AddSlot("Image");
        _heroFrame = heroFrame;
        heroFrame.AttachComponent<RectTransform>();
        heroFrame.AttachComponent<DrawBatchRoot>();
        BrowserParts.Size(heroFrame, HeroWidth, HeroHeight);
        // ring not overlay, a transparent-fill outline panel floods instead of outlining, see
        // WorldCard.FrameThickness
        BrowserParts.Panel(heroFrame, DashTheme.Surface, DashTheme.RadiusCard, DashTheme.Outline, 2f);
        _heroArt = new ArtBlock(_parts, heroFrame, DashTheme.RadiusCard - 2f, 74f, 2f);

        var info = heroRow.AddSlot("Info");
        _detailInfo = info;
        info.AttachComponent<RectTransform>();
        var infoLayout = info.AttachComponent<VerticalLayout>();
        infoLayout.Spacing.Value = DashTheme.Gap;
        infoLayout.StretchWidth.Value = true;
        infoLayout.StretchHeight.Value = false;
        // columns priority, attached after it. a higher priority takes both axes and the column measures 0 fucking tall -xlinka
        var infoSize = BrowserParts.Flex(info, 0f, 0f);
        infoSize.MinWidth.Value = infoSize.PreferredWidth.Value = 440f;
        infoSize.Precedence.Value = 0;

        var chips = info.AddSlot("Chips");
        chips.AttachComponent<RectTransform>();
        BrowserParts.Height(chips, DashTheme.ChipHeight);
        var chipLayout = chips.AttachComponent<HorizontalLayout>();
        chipLayout.Spacing.Value = PillGap;
        chipLayout.StretchWidth.Value = false;
        chipLayout.StretchHeight.Value = false;
        _detailMatureChip = _parts.AddChip(chips, WorldCard.MatureWord.Resolve(), WorldCard.MatureFill, DashTheme.OnAccent, 40f);
        BrowserParts.SetActive(_detailMatureChip.Root, false);
        _detailModeChip = _parts.AddChip(chips, string.Empty, DashTheme.ModeBuilder, DashTheme.OnAccent, 64f);
        _detailSourceChip = _parts.AddChip(chips, string.Empty, DashTheme.Field, DashTheme.TextDim, 72f);
        _detailUsersChip = _parts.AddChip(chips, string.Empty, DashTheme.Field, DashTheme.TextDim, 92f);

        var description = info.AddSlot("Description");
        _detailDescriptionRow = description;
        description.AttachComponent<RectTransform>();
        BrowserParts.Height(description, 56f);
        _detailDescription = _parts.Label(description, string.Empty, DashTheme.FontBody, DashTheme.TextDim,
            BrowserParts.Weight.Regular, TextHorizontalAlignment.Left, wrap: true);

        _detailTagsRow = info.AddSlot("Tags");
        _detailTagsRow.AttachComponent<RectTransform>();
        BrowserParts.Height(_detailTagsRow, 20f);
        _detailTags = _parts.Label(_detailTagsRow, string.Empty, DashTheme.FontSmall, DashTheme.Accent, BrowserParts.Weight.Semibold);
        _detailTagsRow.ActiveSelf.Value = false;

        var facts = info.AddSlot("Facts");
        facts.AttachComponent<RectTransform>();
        BrowserParts.Height(facts, 36f);
        _detailFacts = _parts.Label(facts, string.Empty, DashTheme.FontSmall, DashTheme.TextMuted,
            BrowserParts.Weight.Regular, wrap: true);

        var actions = info.AddSlot("Actions");
        actions.AttachComponent<RectTransform>();
        var actionLayout = actions.AttachComponent<WrapLayout>();
        actionLayout.Spacing.Value = DashTheme.Gap;
        actionLayout.LineSpacing.Value = DashTheme.Gap;
        _detailPrimary = _parts.AddButton(actions, ActionJoin.Resolve(), 132f, DashTheme.ControlHeight, DashTheme.Accent,
            DashTheme.AccentHover, DashTheme.AccentPressed, DashTheme.OnAccent,
            BrowserParts.Weight.Semibold, () => _primaryAction?.Invoke());
        _detailPrimary.Text.Size.Value = DashTheme.FontBody;
        // bound once, rebinding on every live update re-registers the same label every second
        var closeLabel = "Worlds.Close.Button".AsLocale("Close");
        _detailSecondary = _parts.AddButton(actions, closeLabel.Resolve(), 112f, DashTheme.ControlHeight, DashTheme.Surface,
            DashTheme.SurfaceHover, DashTheme.SurfacePressed, DashTheme.Text,
            BrowserParts.Weight.Semibold, () => _secondaryAction?.Invoke());
        _detailSecondary.Text.Size.Value = DashTheme.FontBody;
        LocaleTextRegistry.Bind(_detailSecondary.Text, in closeLabel);

        // orb and portal land in the current world so its gated on ITS spawn rules, not this screens
        _detailOrb = Keyed(_parts.AddButton(actions, GetOrbLabel.Resolve(), 112f, DashTheme.ControlHeight, DashTheme.Surface,
            DashTheme.SurfaceHover, DashTheme.SurfacePressed, DashTheme.Text,
            BrowserParts.Weight.Semibold, () => _orbAction?.Invoke()), GetOrbLabel);
        _detailOrb.Text.Size.Value = DashTheme.FontBody;
        _detailPortal = Keyed(_parts.AddButton(actions, DropPortalLabel.Resolve(), 132f, DashTheme.ControlHeight, DashTheme.Surface,
            DashTheme.SurfaceHover, DashTheme.SurfacePressed, DashTheme.Text,
            BrowserParts.Weight.Semibold, () => _portalAction?.Invoke()), DropPortalLabel);
        _detailPortal.Text.Size.Value = DashTheme.FontBody;
        _detailHost = _parts.AddButton(actions, ActionHostOwn.Resolve(), 132f, DashTheme.ControlHeight, DashTheme.Surface,
            DashTheme.SurfaceHover, DashTheme.SurfacePressed, DashTheme.Text,
            BrowserParts.Weight.Semibold, HostDetailWorldAs);
        _detailHost.Text.Size.Value = DashTheme.FontBody;
        _detailManage = _parts.AddButton(actions, ActionManage.Resolve(), 112f, DashTheme.ControlHeight, DashTheme.Surface,
            DashTheme.SurfaceHover, DashTheme.SurfacePressed, DashTheme.Text,
            BrowserParts.Weight.Semibold, ManageDetailWorld);
        _detailManage.Text.Size.Value = DashTheme.FontBody;
        _detailReport = _parts.AddButton(actions, WorldReportForm.Report.Resolve(), 92f, DashTheme.ControlHeight, DashTheme.Surface,
            DashTheme.SurfaceHover, DashTheme.SurfacePressed, DashTheme.TextDim,
            BrowserParts.Weight.Semibold, ToggleReport);
        _detailReport.Text.Size.Value = DashTheme.FontBody;
        _detailPublish = _parts.AddButton(actions, ActionPublish.Resolve(), 112f, DashTheme.ControlHeight, DashTheme.Surface,
            DashTheme.SurfaceHover, DashTheme.SurfacePressed, DashTheme.Text,
            BrowserParts.Weight.Semibold, PublishDetailWorld);
        _detailPublish.Text.Size.Value = DashTheme.FontBody;
        HidePublishedActions();

        _detailLinkHintRow = info.AddSlot("LinkHint");
        _detailLinkHintRow.AttachComponent<RectTransform>();
        BrowserParts.Height(_detailLinkHintRow, 42f);
        _detailLinkHint = _parts.Label(_detailLinkHintRow, string.Empty, DashTheme.FontSmall, DashTheme.Warning,
            BrowserParts.Weight.Regular, wrap: true);
        BrowserParts.SetActive(_detailLinkHintRow, false);

        _reportForm = new WorldReportForm(this, _parts, _detailContent, () =>
        {
            _detailSizer.Invalidate();
            MarkDirty();
        });

        _detailPeople = new WorldDetailPeople(_parts, _detailContent);
        var header = _detailContent.AddSlot("SessionsHeader");
        header.AttachComponent<RectTransform>();
        BrowserParts.Height(header, SectionHeaderHeight);
        _sessionsHeader = _parts.Label(header, SessionsHeading(0).Resolve(), DashTheme.FontLabel, DashTheme.TextMuted,
            BrowserParts.Weight.Semibold);
        var rule = header.AddSlot("Rule");
        BrowserParts.PinBottom(rule.AttachComponent<RectTransform>(), 0f, 1f);
        rule.AttachComponent<Image>().Tint.Value = DashTheme.Divider;
        _sessionsHeaderSlot = header;

        _strip = new SessionStrip(_parts, _detailContent);
        _strip.ThumbnailFor = entry => OfferThumbnail("session|" + entry.SessionId, entry.ThumbnailBase64, entry.ThumbnailUrl);
        _strip.ForgetThumbnail = id => _thumbnails.Forget("session|" + id);
        _strip.SessionPicked += _ => { _detailPicked = true; _dataDirty = true; MarkDirty(); };
        _strip.JoinRequested += JoinSession;

        _detailPage.ActiveSelf.Value = false;
    }

    private void BuildPagerRow(Slot column)
    {
        _pagerRow = column.AddSlot("Pager");
        _pagerRow.AttachComponent<RectTransform>();
        _pagerRow.AttachComponent<DrawBatchRoot>();
        BrowserParts.Height(_pagerRow, PagerHeight);
        var row = _pagerRow.AttachComponent<HorizontalLayout>();
        row.Spacing.Value = PillGap;
        row.StretchWidth.Value = false;
        row.StretchHeight.Value = true;

        var countSlot = _pagerRow.AddSlot("Count");
        countSlot.AttachComponent<RectTransform>();
        countSlot.AttachComponent<LayoutElement>().FlexibleWidth.Value = 1f;
        _pagerCount = _parts.Label(countSlot, string.Empty, DashTheme.FontSmall, DashTheme.TextMuted,
            BrowserParts.Weight.Regular);

        _pagerPrev = _parts.AddButton(_pagerRow, "‹", 34f, PagerHeight, DashTheme.Surface,
            DashTheme.SurfaceHover, DashTheme.SurfacePressed, DashTheme.Text,
            BrowserParts.Weight.Semibold, PrevGridPage);

        var pageSlot = _pagerRow.AddSlot("Page");
        pageSlot.AttachComponent<RectTransform>();
        BrowserParts.Size(pageSlot, 72f, PagerHeight);
        _pagerPage = _parts.Label(pageSlot, string.Empty, DashTheme.FontSmall, DashTheme.TextDim,
            BrowserParts.Weight.Regular, TextHorizontalAlignment.Center);

        _pagerNext = _parts.AddButton(_pagerRow, "›", 34f, PagerHeight, DashTheme.Surface,
            DashTheme.SurfaceHover, DashTheme.SurfacePressed, DashTheme.Text,
            BrowserParts.Weight.Semibold, NextGridPage);

        _pagerRow.ActiveSelf.Value = false;
    }

    private bool OnFeedFilter => _filter is Filter.Published or Filter.Featured or Filter.Mine;

    private PublishedFeed.Kind FeedKind => _filter switch
    {
        Filter.Featured => PublishedFeed.Kind.Featured,
        Filter.Mine => PublishedFeed.Kind.Mine,
        _ => PublishedFeed.Kind.Published,
    };

    private void OnFeedChanged()
    {
        _dataDirty = true;
        EnsureTagPills();
    }

    private int PageCount()
    {
        // cap is on what this screen holds. service-paged lists hold one page at a time, so no cap
        int held = OnFeedFilter ? _matchCount : System.Math.Min(_matchCount, MaxResults);
        return System.Math.Max(1, (held + GridPageSize - 1) / GridPageSize);
    }

    private void PrevGridPage()
    {
        if (_gridPage <= 0)
            return;
        _gridPage--;
        _dataDirty = true;
        MarkDirty();
    }

    private void NextGridPage()
    {
        if (_gridPage >= PageCount() - 1)
            return;
        _gridPage++;
        _dataDirty = true;
        MarkDirty();
    }

    private void UpdatePager()
    {
        if (_pagerRow == null || _pagerRow.IsDestroyed)
            return;

        int pages = PageCount();
        bool show = _page == Page.Grid && _matchCount > 0 && (pages > 1 || _capped);
        BrowserParts.SetActive(_pagerRow, show);
        if (!show)
            return;

        int held = OnFeedFilter ? _matchCount : System.Math.Min(_matchCount, MaxResults);
        int start = _gridPage * GridPageSize;
        int end = System.Math.Min(held, start + GridPageSize);
        BrowserParts.SetText(_pagerCount, (_capped
            ? PagerCapped(start + 1, end, held, _matchCount)
            : PagerRange(start + 1, end, held)).Resolve());
        BrowserParts.SetText(_pagerPage, $"{_gridPage + 1} / {pages}");
        _pagerPrev.SetEnabled(_gridPage > 0);
        _pagerNext.SetEnabled(_gridPage < pages - 1);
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

    // FILTER AND PAGES

    private void SelectFilter(Filter filter)
    {
        _filter = filter;
        _sidebar.Select((int)filter);
        _detailKind = DetailKind.None;
        _detailKey = string.Empty;
        _strip.Clear();
        _gridPage = 0;
        _page = Page.Grid;
        ApplyPageVisibility();
        if (OnFeedFilter)
            _feed.Refresh();
        _dataDirty = true;
        MarkDirty();
    }

    private void OpenCreate()
    {
        EnsureHostGroups();
        FollowDefaultAccess();
        if (_focus == FieldFocus.Query)
            SetFieldFocus(FieldFocus.None);
        _detailKind = DetailKind.None;
        _detailKey = string.Empty;
        _strip.Clear();
        _page = Page.Create;
        BrowserParts.SetText(_backName, WorldsLocale.CreateTitle.Resolve());
        ApplyPageVisibility();
        MarkDirty();
    }

    private void GoBack()
    {
        if (_page == Page.Grid)
            return;
        _detailKind = DetailKind.None;
        _detailKey = string.Empty;
        _strip.Clear();
        _page = Page.Grid;
        ApplyPageVisibility();
        _dataDirty = true;
        MarkDirty();
    }

    private void ApplyPageVisibility()
    {
        BrowserParts.SetActive(_browsePage, _page == Page.Grid);
        BrowserParts.SetActive(_detailPage, _page == Page.Detail);
        BrowserParts.SetActive(_createPage, _page == Page.Create);
        BrowserParts.SetActive(_publishPage.Root, _page == Page.Publish);
        BrowserParts.SetActive(_hostAsPage.Root, _page == Page.HostAs);
        BrowserParts.SetActive(_tagRow, _page == Page.Grid && _filter == Filter.Published);
        BrowserParts.SetActive(_querySlot, _page == Page.Grid);
        UpdatePager();
        BrowserParts.SetActive(_backSlot, _page != Page.Grid);
        _clearQuery.SetActive(_page == Page.Grid && _query.Length > 0);
    }

    // SHOW / LIVE UPDATES

    protected override void OnShow()
    {
        base.OnShow();
        Subscribe();
        RefreshMyGroups();
        _ = Lumora.Core.AccountEmail.RecheckAsync();
        _dataDirty = true;
        World?.RunInUpdates(2, UpdateScrollHandle);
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

        var loader = Lumora.Core.Engine.Current?.WorldLoadingService;
        if (loader != null && !ReferenceEquals(loader, _hookedLoader))
        {
            if (_hookedLoader != null)
            {
                _hookedLoader.OnLoadingProgress -= OnLoadingChanged;
                _hookedLoader.OnLoadingComplete -= OnLoadingChanged;
                _hookedLoader.OnLoadingFailed -= OnLoadingChanged;
            }
            loader.OnLoadingProgress += OnLoadingChanged;
            loader.OnLoadingComplete += OnLoadingChanged;
            loader.OnLoadingFailed += OnLoadingChanged;
            _hookedLoader = loader;
        }

        // resolving the browser also starts LAN discovery, idempotent, and sessions keep arriving from then on
        var browser = GetBrowser();
        if (browser != null && !ReferenceEquals(browser, _hookedBrowser))
        {
            if (_hookedBrowser != null)
            {
                _hookedBrowser.OnSessionFound -= OnSessionChanged;
                _hookedBrowser.OnSessionUpdated -= OnSessionChanged;
                _hookedBrowser.OnSessionLost -= OnSessionLost;
            }
            browser.OnSessionFound += OnSessionChanged;
            browser.OnSessionUpdated += OnSessionChanged;
            browser.OnSessionLost += OnSessionLost;
            _hookedBrowser = browser;
        }

        var social = Lumora.Core.Engine.Current?.Social;
        if (!ReferenceEquals(social, _hookedSocial))
        {
            UnhookSocial();
            if (social != null)
            {
                social.Changed += OnFriendsChanged;
                social.PresenceChanged += OnFriendMoved;
            }
            _hookedSocial = social;
        }
    }

    private void UnhookSocial()
    {
        if (_hookedSocial == null)
            return;
        _hookedSocial.Changed -= OnFriendsChanged;
        _hookedSocial.PresenceChanged -= OnFriendMoved;
        _hookedSocial = null;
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
        if (_hookedLoader != null)
        {
            _hookedLoader.OnLoadingProgress -= OnLoadingChanged;
            _hookedLoader.OnLoadingComplete -= OnLoadingChanged;
            _hookedLoader.OnLoadingFailed -= OnLoadingChanged;
            _hookedLoader = null;
        }
        if (_hookedBrowser != null)
        {
            _hookedBrowser.OnSessionFound -= OnSessionChanged;
            _hookedBrowser.OnSessionUpdated -= OnSessionChanged;
            _hookedBrowser.OnSessionLost -= OnSessionLost;
            _hookedBrowser = null;
        }
        UnhookSocial();
    }

    // LAN discovery fires on its own thread, handlers only set a flag, the writes happen in OnUpdate on the world thread
    private void OnWorldsChanged(World world) => _dataDirty = true;
    private void OnFocusedWorldChanged(World oldWorld, World newWorld) => _dataDirty = true;
    private void OnLoadingChanged(Management.WorldLoadingOperation operation) => _dataDirty = true;
    private void OnSessionChanged(SessionListEntry entry) => _dataDirty = true;
    private void OnSessionLost(string sessionId) => _dataDirty = true;
    private void OnFriendsChanged() => _dataDirty = true;
    private void OnFriendMoved(string userId) => _dataDirty = true;

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (Slot?.IsActive != true) return;
        _refreshCountdown -= delta;
        if (_refreshCountdown <= 0f)
        {
            _refreshCountdown = 1f;
            _dataDirty = true; // previews and presence change without session discovery too
        }
        if (_faces.Settle())
        {
            _facesLanded++;
            _dataDirty = true;
        }
        if (_page == Page.Detail)
            FitDetail();
        if (_page == Page.Publish)
            _publishPage.Tick();
        if (_page == Page.HostAs)
            _hostAsPage.Tick();
        _feed.Tick(delta, _page == Page.Grid && OnFeedFilter);
        if (_page == Page.Create && _createSizer != null)
        {
            float width = _createSizer.Slot.GetComponent<RectTransform>()?.ArrangedRect.width ?? 0f;
            if (width > 0f && MathF.Abs(width - _createWidth) > 0.5f)
            {
                _createWidth = width;
                _createSizer.Invalidate();
            }
            _createScrollbar?.Refresh();
        }
        if (!_dataDirty)
            return;
        _dataDirty = false;
        if (IsDestroyed || Slot == null || !Slot.ActiveSelf.Value)
            return;
        CollectData();
        SyncCounts();
        SyncGrid();
        SyncDetail();
        UpdateStatusLine();
        // NOT MarkDirty(), thats a full canvas rebuild and this runs once a second ffs. writes above are
        // equality-gated
        // and dirty only their chunk
        // full dirty only for structural changes, a card added or moved
        if (_structural)
        {
            _structural = false;
            MarkDirty();
        }
    }

    private void RefreshRequested()
    {
        // LAN discovery is continuous, Refresh only forces the directory poll early
        GetBrowser()?.RequestRefresh();
        _feed.Refresh();
        if (_page == Page.Detail && _detailKind == DetailKind.Published)
            AskDetailWorld(_detailKey.Substring("pub|".Length));
        _dataDirty = true;
    }

    // DATA

    private void CollectData()
    {
        _openWorlds.Clear();
        _sessions.Clear();
        _worldsByKey.Clear();
        _groups.Clear();
        _friends.Collect(Lumora.Core.Engine.Current?.Social);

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
                _friends.Place(world.SessionID?.Value);
            }

            var browser = GetBrowser();
            var sessions = browser?.GetSessions();
            if (sessions != null)
            {
                foreach (var entry in sessions)
                {
                    if (entry == null || entry.JoinUrl == null)
                        continue;   // nothing to join means nothing to show
                    _friends.Place(entry.SessionId);
                    if (IsAlreadyOpen(entry))
                        continue;   // already a card in Open, don't list it twice
                    _sessions.Add(entry);
                }
            }
            AddFriendSessions(browser);
        }
        _friends.Finish();

        // same place, several hosts, one card. groups are pooled by key so they keep identity across ticks
        foreach (var group in _groupsByKey.Values)
            group.Sessions.Clear();
        for (int i = 0; i < _sessions.Count; i++)
        {
            var entry = _sessions[i];
            string key = WorldGroup.KeyOf(entry);
            if (!_groupsByKey.TryGetValue(key, out var group))
            {
                group = new WorldGroup(key);
                _groupsByKey[key] = group;
            }
            if (group.Sessions.Count == 0)
                group.DisplayName = string.IsNullOrWhiteSpace(entry.Name) ? UnnamedWorld.Resolve() : entry.Name;
            group.Sessions.Add(entry);
        }
        foreach (var group in _groupsByKey.Values)
        {
            if (group.Sessions.Count > 0)
                _groups.Add(group);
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

    private void AddFriendSessions(SessionBrowser? browser)
    {
        foreach (var id in _friends.Sessions)
        {
            if (_friends.IsPlaced(id))
                continue;
            var found = _friends.LookUp(id, browser, OnFriendSessionLanded);
            if (found == null)
                continue;
            _friends.Place(id);
            if (!IsAlreadyOpen(found))
                _sessions.Add(found);
        }
    }

    private void OnFriendSessionLanded() => _dataDirty = true;

    private IReadOnlyList<FriendInfo>? FriendsIn(World world)
    {
        var friends = _friends.In(world.SessionID?.Value);
        return friends.Count > 0 ? friends : null;
    }

    private List<FriendInfo>? FriendsIn(WorldGroup group)
    {
        List<FriendInfo>? all = null;
        for (int i = 0; i < group.Sessions.Count; i++)
        {
            var friends = _friends.In(group.Sessions[i].SessionId);
            if (friends.Count > 0)
                (all ??= new List<FriendInfo>(friends.Count)).AddRange(friends);
        }
        return all;
    }

    private bool HasFriends(WorldGroup group)
    {
        for (int i = 0; i < group.Sessions.Count; i++)
        {
            if (_friends.In(group.Sessions[i].SessionId).Count > 0)
                return true;
        }
        return false;
    }

    private bool ShowsElsewhere => _filter is Filter.Everything or Filter.Friends;

    private string KeyForWorld(World world)
    {
        if (_keysByWorld.TryGetValue(world, out var key))
            return key;
        // World has no id and its name can change, so the card key is a per-object counter kept while the world is open
        key = "open|" + (++_nextWorldKey).ToString();
        _keysByWorld[world] = key;
        return key;
    }

    // hosted worlds carry the session id on the World. a JOINED world never bloody gets the hosts id, stays
    // "Unknown", so
    // match the connected address against the announced join URL -xlinka
    private bool IsAlreadyOpen(SessionListEntry entry)
    {
        for (int i = 0; i < _openWorlds.Count; i++)
        {
            var world = _openWorlds[i];
            var id = world.SessionID?.Value;
            if (!string.IsNullOrEmpty(entry.SessionId) && !string.IsNullOrEmpty(id)
                && string.Equals(id, entry.SessionId, StringComparison.OrdinalIgnoreCase))
                return true;

            var connected = world.Session?.Connections?.HostConnection?.Address;
            if (connected != null && entry.JoinUrl != null
                && connected.Port == entry.JoinUrl.Port
                && string.Equals(connected.Host, entry.JoinUrl.Host, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    // FILTERING

    private bool WorldPasses(World world) => _filter switch
    {
        Filter.Everything => true,
        Filter.Open => true,
        Filter.Hosting => world.IsAuthority,
        Filter.Builder => world.Mode == WorldMode.Builder,
        Filter.Social => world.Mode == WorldMode.Social,
        Filter.Event => world.Mode == WorldMode.Event,
        // Groups filters on what a world IS like the mode filters, not how it was found, so an open group world
        // belongs in it
        // otherwise hosting one and opening its filter shows an empty grid -xlinka
        Filter.Group => IsMyGroupWorld(world),
        Filter.Friends => FriendsIn(world) != null,
        // LAN and Internet are how a session was FOUND, an already open world wasnt found so its neither -xlinka
        _ => false,
    };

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

    private bool GroupPasses(WorldGroup group) => _filter switch
    {
        Filter.Everything => true,
        Filter.Lan => HasSource(group, SessionSource.Local),
        Filter.Internet => HasSource(group, SessionSource.Internet),
        Filter.Builder => GroupIsMode(group, WorldMode.Builder),
        Filter.Social => GroupIsMode(group, WorldMode.Social),
        Filter.Event => GroupIsMode(group, WorldMode.Event),
        Filter.Group => IsMyGroup(group),
        Filter.Friends => HasFriends(group),
        _ => false,
    };

    // membership from /groups/mine only filters this list, entry is decided by the world's door via the host -xlinka
    private bool IsMyGroup(WorldGroup group)
    {
        if (_myGroupIds.Count == 0)
            return false;
        for (int i = 0; i < group.Sessions.Count; i++)
        {
            if (GroupSessionTags.TryRead(group.Sessions[i].Tags, out var id, out _) && _myGroupIds.Contains(id))
                return true;
        }
        return false;
    }

    private static bool HasSource(WorldGroup group, SessionSource source)
    {
        for (int i = 0; i < group.Sessions.Count; i++)
        {
            if (group.Sessions[i].Source == source)
                return true;
        }
        return false;
    }

    // no mode tag announced = in no mode filter, don't guess a chip
    private static bool GroupIsMode(WorldGroup group, WorldMode mode)
    {
        for (int i = 0; i < group.Sessions.Count; i++)
        {
            if (WorldGroup.TryReadMode(group.Sessions[i].Tags, out var read) && read == mode)
                return true;
        }
        return false;
    }

    private int CountFor(Filter filter)
    {
        switch (filter)
        {
            case Filter.Published: return (int)_feed.CountOf(PublishedFeed.Kind.Published);
            case Filter.Featured: return (int)_feed.CountOf(PublishedFeed.Kind.Featured);
            case Filter.Mine: return (int)_feed.CountOf(PublishedFeed.Kind.Mine);
        }
        int total = 0;
        for (int i = 0; i < _openWorlds.Count; i++)
        {
            var world = _openWorlds[i];
            bool counts = filter switch
            {
                Filter.Everything or Filter.Open => true,
                Filter.Hosting => world.IsAuthority,
                Filter.Builder => world.Mode == WorldMode.Builder,
                Filter.Social => world.Mode == WorldMode.Social,
                Filter.Event => world.Mode == WorldMode.Event,
                Filter.Group => IsMyGroupWorld(world),
                Filter.Friends => FriendsIn(world) != null,
                _ => false,
            };
            if (counts)
                total++;
        }
        for (int i = 0; i < _groups.Count; i++)
        {
            var group = _groups[i];
            bool counts = filter switch
            {
                Filter.Everything => true,
                Filter.Lan => HasSource(group, SessionSource.Local),
                Filter.Internet => HasSource(group, SessionSource.Internet),
                Filter.Builder => GroupIsMode(group, WorldMode.Builder),
                Filter.Social => GroupIsMode(group, WorldMode.Social),
                Filter.Event => GroupIsMode(group, WorldMode.Event),
                Filter.Group => IsMyGroup(group),
                Filter.Friends => HasFriends(group),
                _ => false,
            };
            if (counts)
                total++;
        }
        if (filter == Filter.Friends)
            total += _friends.Elsewhere.Count;
        return total;
    }

    private void SyncCounts()
    {
        foreach (Filter filter in Enum.GetValues<Filter>())
            _sidebar.SetCount((int)filter, CountFor(filter));
    }

    // RENDER (in place)

    private void SyncGrid()
    {
        if (_page != Page.Grid)
            return;

        BuildCards();

        _dead.Clear();
        foreach (var pair in _cards)
        {
            bool stillThere = false;
            for (int i = 0; i < _scratch.Count; i++)
            {
                if (string.Equals(_scratch[i].Key, pair.Key, StringComparison.Ordinal))
                {
                    stillThere = true;
                    break;
                }
            }
            if (!stillThere)
                _dead.Add(pair.Key);
        }
        for (int i = 0; i < _dead.Count; i++)
        {
            if (_cards.TryGetValue(_dead[i], out var dead))
            {
                dead.Destroy();
                _cards.Remove(_dead[i]);
                _structural = true;
            }
            _thumbnails.Forget(_dead[i]);
        }

        for (int i = 0; i < _scratch.Count; i++)
        {
            var data = _scratch[i];
            if (!_cards.TryGetValue(data.Key, out var card))
            {
                card = new WorldCard(_parts, _grid, "Card");
                _cards[data.Key] = card;
                _structural = true;
                var captured = data.Key;
                card.Activate = () => OpenDetail(captured);
            }
            _worldsByKey.TryGetValue(data.Key, out var openWorld);
            card.SetCloseAction(openWorld != null && !openWorld.IsDestroyed && !WorldManager.IsLocalHome(openWorld)
                && FindFallbackWorld(openWorld) != null
                ? () => CloseWorld(openWorld) : null);
            card.Apply(data.Name, data.Meta, data.Mode, data.Badge, data.Highlighted, data.GroupTag, data.Mature);
            card.ApplyArt(data.Art);
            card.ApplyFriends(_parts, _faces, data.Friends, _facesLanded);
        }

        ApplyCardOrder();

        bool empty = _scratch.Count == 0;
        SyncElsewhere();
        BrowserParts.SetActive(_grid, !empty);
        BrowserParts.SetActive(_emptySlot, empty && _elsewhereShown.Count == 0);
        if (empty)
            BrowserParts.SetText(_emptyText, EmptyMessage());

        int columns = ColumnCount();
        int rows = empty ? 0 : (_scratch.Count + columns - 1) / columns;
        _gridHeight = rows == 0
            ? EmptyRowHeight
            : rows * WorldCard.DefaultHeight + (rows - 1) * DashTheme.GapLarge;
        var element = _grid.GetComponent<LayoutElement>();
        if (element != null && !empty)
        {
            BrowserParts.SetFloat(element.MinHeight, _gridHeight);
            BrowserParts.SetFloat(element.PreferredHeight, _gridHeight);
        }

        SetContentHeight();
        UpdateScrollHandle();
        UpdatePager();
        World?.RunInUpdates(1, UpdateScrollHandle);
    }

    // first page only, it's a band above the grid and the pager doesn't count it
    private void SyncElsewhere()
    {
        _elsewhereShown.Clear();
        if (ShowsElsewhere && _gridPage == 0)
        {
            foreach (var friend in _friends.Elsewhere)
            {
                if (Matches(friend.Username, PeopleFormat.WhereLine(friend.Presence)))
                    _elsewhereShown.Add(friend);
            }
        }
        bool show = _elsewhereShown.Count > 0;
        if (_elsewhere.Apply(_elsewhereShown, _facesLanded))
            _structural = true;
        if (_elsewhere.Root.ActiveSelf.Value != show)
        {
            _elsewhere.Root.ActiveSelf.Value = show;
            _structural = true;
        }
        int columns = ColumnCount();
        int rows = (_elsewhereShown.Count + columns - 1) / columns;
        _elsewhereHeight = show ? rows * FriendElsewhereBand.TileHeight + (rows - 1) * DashTheme.Gap : 0f;
        var element = _elsewhere.Root.GetComponent<LayoutElement>();
        if (element != null && show)
        {
            BrowserParts.SetFloat(element.MinHeight, _elsewhereHeight);
            BrowserParts.SetFloat(element.PreferredHeight, _elsewhereHeight);
        }
    }

    private void JoinFriend(string userId)
    {
        var presence = Lumora.Core.Engine.Current?.Social?.FindFriend(userId)?.Presence;
        FriendJoin.Go(presence, World, _dashboard, message => SetStatus(message, DashTheme.Warning));
    }

    private void ApplyCardOrder()
    {
        bool changed = _order.Count != _scratch.Count;
        if (!changed)
        {
            for (int i = 0; i < _order.Count; i++)
            {
                if (!string.Equals(_order[i], _scratch[i].Key, StringComparison.Ordinal))
                {
                    changed = true;
                    break;
                }
            }
        }
        if (!changed)
            return;

        _order.Clear();
        for (int i = 0; i < _scratch.Count; i++)
        {
            string key = _scratch[i].Key;
            _order.Add(key);
            if (_cards.TryGetValue(key, out var card) && !card.Root.IsDestroyed
                && card.Root.SiblingIndex != i)
                card.Root.InsertAtIndex(i);
        }
        _structural = true;
    }

    private void BuildCards()
    {
        _scratch.Clear();
        if (OnFeedFilter)
        {
            BuildFeedCards();
            return;
        }
        var focused = Manager?.FocusedWorld;

        for (int pass = 0; pass < 2; pass++)
        {
            for (int i = 0; i < _openWorlds.Count; i++)
            {
                var world = _openWorlds[i];
                bool isFocused = ReferenceEquals(world, focused);
                if (isFocused != (pass == 0))
                    continue;
                if (!WorldPasses(world))
                    continue;

                bool running = world.State == World.WorldState.Running;
                string name = WorldDisplayName(world);
                var meta = new List<string>(4);
                if (isFocused)
                    meta.Add(CurrentWord.Resolve());
                if (!running || world.IsLoading)
                    meta.Add(world.LoadStateDescription.Resolve());
                meta.Add(UsersWord(world.GetAllUsers().Count).Resolve());
                meta.Add((world.IsAuthority ? HostingWordShort : GuestWord).Resolve());
                string line = string.Join(" · ", meta);
                if (!Matches(name, line))
                    continue;

                string key = KeyForWorld(world);
                var art = OfferThumbnail(key, world.PreviewThumbnailBase64);
                _scratch.Add(new CardData(key, name, line, world.Mode,
                    null, isFocused, art, GroupSessionTags.WorldShortTag(world), FriendsIn(world), IsMature(world)));
            }
        }

        for (int i = 0; i < _groups.Count; i++)
        {
            var group = _groups[i];
            if (!GroupPasses(group))
                continue;
            int users = group.TotalUsers;
            string line = (group.Sessions.Count > 1
                ? UsersAndSessions(users, group.Sessions.Count)
                : UsersWord(users)).Resolve();
            if (!Matches(group.DisplayName, line))
                continue;

            WorldMode? mode = null;
            string? base64 = null;
            string? thumbnailUrl = null;
            string groupTag = string.Empty;
            bool mature = false;
            for (int j = 0; j < group.Sessions.Count; j++)
            {
                mature |= group.Sessions[j].Mature;
                if (mode == null && WorldGroup.TryReadMode(group.Sessions[j].Tags, out var read))
                    mode = read;
                if (groupTag.Length == 0)
                    groupTag = GroupSessionTags.ReadShortTag(group.Sessions[j].Tags);
                base64 ??= group.Sessions[j].ThumbnailBase64;
                if (string.IsNullOrEmpty(thumbnailUrl)) thumbnailUrl = group.Sessions[j].ThumbnailUrl;
            }

            string key = "live|" + group.Key;
            var art = OfferThumbnail(key, base64, thumbnailUrl);
            _scratch.Add(new CardData(key, group.DisplayName, line, mode,
                group.Sessions.Count > 1 ? SessionsWord(group.Sessions.Count).Resolve() : null, false, art, groupTag, FriendsIn(group), mature));
        }

        if (_filter == Filter.Everything)
            PinCardsWithFriends();
        PageCards();
    }

    // content service worlds with their live sessions on top. paged by the service, so the pager reads its total
    private void BuildFeedCards()
    {
        _feed.Want(FeedKind, _query, _filter == Filter.Published ? _pickedTags : Array.Empty<string>(), _gridPage, GridPageSize, _query != _feedQuery);
        _feedQuery = _query;
        for (int i = 0; i < _feed.Items.Count; i++)
        {
            var world = _feed.Items[i];
            if (_filter == Filter.Mine && !Matches(world.Name, world.Description))
                continue;
            _groupsByKey.TryGetValue("id:" + world.Id, out var group);
            bool live = group != null && group.Sessions.Count > 0;

            var meta = new List<string>(3);
            if (live)
            {
                meta.Add(CardHere.WithArgs(group!.TotalUsers).Resolve());
                if (group.Sessions.Count > 1)
                    meta.Add(SessionsWord(group.Sessions.Count).Resolve());
            }
            if (!string.IsNullOrEmpty(world.OwnerName))
                meta.Add(CardBy.WithArgs(world.OwnerName!).Resolve());

            string key = "pub|" + world.Id;
            WorldMode? mode = Enum.TryParse<WorldMode>(world.ModeLock ?? world.Version?.Mode, ignoreCase: true, out var read) ? read : null;
            _thumbnails.OfferHash(key, world.ThumbnailHash);
            _scratch.Add(new CardData(key, world.Name, string.Join(" · ", meta), mode, FeedBadge(world),
                PublishedWorldDoor.OpenHere(world.Id) != null, _thumbnails.Get(key), string.Empty, live ? FriendsIn(group!) : null, world.Mature));
        }
        _matchCount = _filter == Filter.Mine && _query.Length > 0 ? _scratch.Count : (int)System.Math.Min(_feed.Total, int.MaxValue);
        _capped = false;
    }

    private string? FeedBadge(PublishedWorldInfo world)
    {
        if (_filter == Filter.Mine)
        {
            if (world.Moderation is "Hidden" or "TakenDown")
                return BadgeHidden.Resolve();
            return world.Visibility switch
            {
                WorldVisibility.Listed => PublishPage.Listed.Resolve(),
                WorldVisibility.Unlisted => PublishPage.Unlisted.Resolve(),
                _ => PublishPage.Private.Resolve(),
            };
        }
        return _filter == Filter.Published && world.Featured ? BadgeFeatured.Resolve() : null;
    }

    private void PinCardsWithFriends()
    {
        _pinScratch.Clear();
        for (int i = 0; i < _scratch.Count; i++)
        {
            if (_scratch[i].Friends != null)
                _pinScratch.Add(_scratch[i]);
        }
        if (_pinScratch.Count == 0)
            return;
        for (int i = 0; i < _scratch.Count; i++)
        {
            if (_scratch[i].Friends == null)
                _pinScratch.Add(_scratch[i]);
        }
        _scratch.Clear();
        _scratch.AddRange(_pinScratch);
    }

    // cap first, then cut to the page. everything downstream reads _scratch, so cards are only built for what's on
    // screen
    // the cap is a hard ceiling on cards and thumbnails alive at once -xlinka
    private void PageCards()
    {
        _matchCount = _scratch.Count;
        _capped = _matchCount > MaxResults;
        if (_capped)
            _scratch.RemoveRange(MaxResults, _scratch.Count - MaxResults);

        int pages = PageCount();
        if (_gridPage > pages - 1)
            _gridPage = pages - 1;
        if (_gridPage < 0)
            _gridPage = 0;

        int start = _gridPage * GridPageSize;
        if (start > 0)
            _scratch.RemoveRange(0, System.Math.Min(start, _scratch.Count));
        if (_scratch.Count > GridPageSize)
            _scratch.RemoveRange(GridPageSize, _scratch.Count - GridPageSize);
    }

    private string EmptyMessage()
    {
        if (_query.Length > 0)
            return EmptyNoMatch(_query).Resolve();
        if (Manager == null)
            return EmptyNoManager.Resolve();
        if (OnFeedFilter)
        {
            if (_feed.Problem != null)
                return _feed.Problem;
            if (!_feed.Answered || _feed.Loading)
                return FeedLoading.Resolve();
        }
        return _filter switch
        {
            Filter.Published => (_pickedTags.Count > 0 ? PublishedEmptyTagged : PublishedEmpty).Resolve(),
            Filter.Featured => FeaturedEmpty.Resolve(),
            Filter.Mine => (Lumora.Core.Engine.Current?.CDNClient?.IsAuthenticated == true ? MineEmpty : MineSignedOut).Resolve(),
            Filter.Open => EmptyOpen.Resolve(),
            Filter.Hosting => EmptyHosting.Resolve(),
            Filter.Group => (HostForGroups.SignedIn ? GroupsEmpty : GroupsSignedOut).Resolve(),
            Filter.Friends => (_friends.SignedIn ? FriendsEmpty : FriendsSignedOut).Resolve(),
            Filter.Lan or Filter.Internet => LiveEmptyMessage(),
            Filter.Builder or Filter.Social or Filter.Event => EmptyMode(_filter.ToString()).Resolve(),
            _ => _openWorlds.Count == 0
                ? EmptyOpen.Resolve()
                : LiveEmptyMessage(),
        };
    }

    private string LiveEmptyMessage()
    {
        var browser = GetBrowser();
        if (_sessions.Count > 0)
            return EmptyNoSessionMatch.Resolve();
        if (Lumora.Core.Security.Integrity.GameIntegrity.IsReady && Lumora.Core.Security.Integrity.BuildIdentity.IsModified)
            return Lumora.Core.Security.Integrity.IntegrityLocale.ListNote.Resolve();
        if (browser?.IsScanning.Value != true)
            return EmptyNoSessions.Resolve();
        if (browser.BackendUnreachable)
            return EmptyScanningLan.Resolve();
        return EmptyScanning.Resolve();
    }

    // same arithmetic as WrapLayout, so the content height pinned here matches the real layout
    private int ColumnCount()
    {
        float width = _viewportRect.ArrangedRect.width;
        if (width <= LaidOutViewportFloor)
            return 4;   // pre-layout guess at what the card width fits across the content area
        float step = WorldCard.DefaultWidth + DashTheme.GapLarge;
        int columns = (int)((width - 2f + DashTheme.GapLarge) / step);
        return columns < 1 ? 1 : columns;
    }

    private void SetContentHeight()
    {
        float total = _scratch.Count == 0 ? (_elsewhereShown.Count > 0 ? 0f : EmptyRowHeight) : _gridHeight;
        if (_elsewhereShown.Count > 0)
            total += _elsewhereHeight + (_scratch.Count > 0 ? DashTheme.GapLarge : 0f);
        var offsetMin = _contentRect.OffsetMin.Value;
        if (MathF.Abs(offsetMin.y + total) > 0.01f)
            _contentRect.OffsetMin.Value = new float2(offsetMin.x, -total);
    }

    // THUMBNAILS

    private IAssetProvider<TextureAsset>? OfferThumbnail(string key, string? base64, string? url = null)
    {
        if (!string.IsNullOrEmpty(base64))
            _thumbnails.OfferBase64(key, base64, OnThumbnailReady);
        else if (!string.IsNullOrEmpty(url))
            _thumbnails.OfferUrl(key, url);
        return _thumbnails.Get(key);
    }

    private void OnThumbnailReady()
    {
        _dataDirty = true;
        MarkDirty();
    }

    // DETAIL VIEW

    private void OpenDetail(string key)
    {
        // sessions of a published world open that world's page, which lists its sessions
        if (key.StartsWith("live|id:W-", StringComparison.Ordinal))
            key = "pub|" + key.Substring("live|id:".Length);

        if (key.StartsWith("pub|", StringComparison.Ordinal))
        {
            _detailKind = DetailKind.Published;
            string worldId = key.Substring("pub|".Length);
            _detailWorld = _feed.Find(worldId) ?? PublishedWorldLookup.Read(worldId)?.World;
            _detailRefusal = null;
            _reportForm.Close();
            AskDetailWorld(worldId);
        }
        else if (key.StartsWith("live|", StringComparison.Ordinal))
            _detailKind = DetailKind.Live;
        else if (key.StartsWith("open|", StringComparison.Ordinal))
            _detailKind = DetailKind.Open;
        else
            return;

        _detailKey = key;
        _detailPicked = false;
        _strip.Clear();
        if (_focus != FieldFocus.None)
            SetFieldFocus(FieldFocus.None);
        _page = Page.Detail;
        ApplyPageVisibility();
        _dataDirty = true;
        MarkDirty();
    }

    private void CloseDetail()
    {
        if (_detailKind == DetailKind.None)
            return;
        GoBack();
    }

    private void SyncDetail()
    {
        if (_page != Page.Detail)
            return;

        switch (_detailKind)
        {
            case DetailKind.Live: SyncLiveDetail(); break;
            case DetailKind.Open: SyncOpenDetail(); break;
            case DetailKind.Published: SyncPublishedDetail(); break;
        }
    }

    private void FitDetail()
    {
        float width = SettingsUI.Rect(_detailContent).ArrangedRect.width;
        if (width > LaidOutViewportFloor && MathF.Abs(width - _detailWidth) > .5f)
        {
            _detailWidth = width;
            float imageWidth = MathF.Min(320f, width);
            BrowserParts.Size(_heroFrame, imageWidth, imageWidth * 9f / 16f);
            float infoWidth = width >= 720f ? width - imageWidth - DashTheme.GapLarge : width;
            var size = _detailInfo.GetComponent<LayoutElement>()!;
            size.MinWidth.Value = size.PreferredWidth.Value = infoWidth;
            _detailSizer.Invalidate();
        }
        _detailScrollbar.Refresh();
    }

    private void SetDetailDescription(string? description)
    {
        BrowserParts.SetActive(_detailDescriptionRow, !string.IsNullOrWhiteSpace(description));
        BrowserParts.SetText(_detailDescription, description ?? string.Empty);
    }

    private void HidePublishedActions()
    {
        _detailHost.SetActive(false);
        _detailManage.SetActive(false);
        _detailReport.SetActive(false);
        _detailPublish.SetActive(false);
        BrowserParts.SetActive(_detailTagsRow, false);
        BrowserParts.SetActive(_reportForm?.Root, false);
    }

    private void AskDetailWorld(string worldId)
    {
        var client = Lumora.Core.Engine.Current?.CDNClient;
        if (client == null)
            return;
        int ticket = ++_detailTicket;
        StartTask(async () =>
        {
            var read = await client.GetPublishedWorld(worldId);
            await WorldContext.ToWorld();
            if (ticket != _detailTicket || IsDestroyed)
                return;
            if (read.Success && read.Data != null)
            {
                _detailWorld = read.Data;
                _detailRefusal = null;
                PublishedWorldLookup.Remember(read.Data);
            }
            else if (read.Status is not (System.Net.HttpStatusCode.ServiceUnavailable or System.Net.HttpStatusCode.RequestTimeout))
            {
                _detailWorld = null;
                _detailRefusal = PublishedWorldWords.Problem(read.Error, read.Message);
            }
            _dataDirty = true;
            MarkDirty();
        });
    }

    private void SyncPublishedDetail()
    {
        string worldId = _detailKey.Substring("pub|".Length);
        var info = _detailWorld is { } known && known.Id == worldId ? known : null;
        _groupsByKey.TryGetValue("id:" + worldId, out var group);
        bool live = group != null && group.Sessions.Count > 0;
        var openHere = PublishedWorldDoor.OpenHere(worldId);

        string name = info?.Name ?? group?.DisplayName ?? string.Empty;
        BrowserParts.SetText(_backName, BrowserParts.Truncate(name, 36));

        WorldMode? mode = Enum.TryParse<WorldMode>(info?.ModeLock ?? info?.Version?.Mode, ignoreCase: true, out var parsed) ? parsed : null;
        _heroArt.SetPlaceholder(mode, name);
        _thumbnails.OfferHash(_detailKey, info?.ThumbnailHash);
        _heroArt.SetTexture(_thumbnails.Get(_detailKey));

        int users = live ? group!.TotalUsers : 0;
        ApplyDetailChips(mode, info?.Featured == true ? BadgeFeatured.Resolve() : DetailSource.Resolve(),
            live ? CardHere.WithArgs(users).Resolve() : null, info?.Mature == true);
        SetDetailDescription(info?.Description);

        var tags = new List<string>();
        if (info != null)
        {
            foreach (var tag in info.Tags)
                tags.Add("#" + WorldTagWords.Label(tag));
        }
        BrowserParts.SetActive(_detailTagsRow, tags.Count > 0);
        BrowserParts.SetText(_detailTags, string.Join("   ", tags));

        _friendScratch.Clear();
        if (live && FriendsIn(group!) is { } here)
            _friendScratch.AddRange(here);
        _detailFriends.Apply(_friendScratch, _facesLanded);

        BrowserParts.SetText(_detailFacts, PublishedFacts(info, live, group, openHere != null));

        BrowserParts.SetActive(_sessionsHeaderSlot, live);
        _strip.SetActive(live);
        _strip.Apply(live ? group!.Sessions : (IReadOnlyList<SessionListEntry>)Array.Empty<SessionListEntry>());
        BrowserParts.SetText(_sessionsHeader, SessionsHeading(live ? group!.Sessions.Count : 0).Resolve());
        if (live && !_detailPicked)
        {
            for (int i = 0; i < group!.Sessions.Count; i++)
            {
                string id = group.Sessions[i].SessionId;
                if (_friends.In(id).Count == 0)
                    continue;
                if (!string.Equals(_strip.SelectedId, id, StringComparison.OrdinalIgnoreCase))
                    _strip.Select(id, notify: false);
                break;
            }
        }
        var target = live ? _strip.Selected?.Entry ?? group!.Preferred : null;
        ApplyListedPeople(target);

        bool gone = _detailRefusal != null;
        _detailSecondary.SetActive(false);
        if (openHere != null)
        {
            var captured = openHere;
            bool focused = ReferenceEquals(openHere, Manager?.FocusedWorld);
            _primaryAction = () => FocusWorld(captured);
            _detailPrimary.SetLabel((focused ? CurrentWord : ActionFocus).Resolve());
            _detailPrimary.SetEnabled(!focused);
        }
        else if (target != null)
        {
            _primaryAction = () => JoinSession(target);
            _detailPrimary.SetLabel((target.HasSpace ? ActionJoin : ActionFull).Resolve());
            _detailPrimary.SetEnabled(target.HasSpace);
        }
        else
        {
            _primaryAction = HostDetailWorld;
            _detailPrimary.SetLabel(ActionHost.Resolve());
            _detailPrimary.SetEnabled(info != null && !_hosting);
        }
        _detailHost.SetActive(openHere == null && info != null);
        _detailHost.SetEnabled(!_hosting);
        _detailHost.SetLabel((target != null ? ActionHostOwn : HostAsPage.MenuLabel).Resolve());
        _detailManage.SetActive(info is { CanEdit: true });
        _detailReport.SetActive(info != null && !info.OwnerSide && !gone);
        _detailPublish.SetActive(false);

        // orbs need a record to point at, a removed world's page has none
        var into = Lumora.Core.Engine.Current?.WorldManager?.FocusedWorld;
        bool spawnable = WorldLink.CanSpawnIn(into, out var spawnReason);
        _detailOrb.SetActive(true);
        _detailOrb.SetEnabled(info != null);
        ShowLinkHint(spawnable ? null : spawnReason);
        var world = into;
        _orbAction = info == null ? null : spawnable
            ? () => SpawnOrbForPublished(world!, info)
            : () => SetStatus(spawnReason ?? NothingToLink.Resolve(), DashTheme.Warning);
        _detailPortal.SetActive(target != null);
        _detailPortal.SetEnabled(true);
        if (target != null)
        {
            bool shareable = WorldLink.CanShareSession(target, out var shareReason);
            string? reason = spawnable ? shareReason : spawnReason;
            _portalAction = spawnable && shareable
                ? () => DropPortalForSession(world!, target)
                : () => SetStatus(reason ?? NothingToLink.Resolve(), DashTheme.Warning);
        }
    }

    private string PublishedFacts(PublishedWorldInfo? info, bool live, WorldGroup? group, bool hereAlready)
    {
        if (_detailRefusal != null)
            return _detailRefusal;
        if (info == null)
            return DetailLoading.Resolve();
        var facts = new List<string>(4);
        if (!string.IsNullOrEmpty(info.OwnerName))
            facts.Add(DetailBy.WithArgs(info.OwnerName!).Resolve());
        if (info.Version != null)
            facts.Add(DetailVersion.WithArgs(info.Version.Number).Resolve());
        if (info.Version != null && info.Version.TotalBytes > 0)
            facts.Add(Inventory.FormatBytes(info.Version.TotalBytes));
        if (live)
            facts.Add(DetailSessions.WithArgs(group!.Sessions.Count).Resolve());
        string line = string.Join(" · ", facts);
        if (info.Moderation == "Hidden" && !string.IsNullOrEmpty(info.HiddenReason))
            return line + "\n" + DetailHiddenBy.WithArgs(info.HiddenReason!).Resolve();
        return live || hereAlready ? line : line + "\n" + DetailNobody.Resolve();
    }

    private void SpawnOrbForPublished(World into, PublishedWorldInfo info)
    {
        bool queued = WorldOrb.SpawnForPublished(into, info, out var reason);
        ReportLink(queued, "orb", info.Name, reason);
    }

    private void HostDetailWorld()
    {
        string worldId = _detailKey.StartsWith("pub|", StringComparison.Ordinal) ? _detailKey.Substring("pub|".Length) : string.Empty;
        if (_hosting || worldId.Length == 0)
            return;
        _hosting = true;
        string name = _detailWorld?.Name ?? worldId;
        SetStatus(HostingWord.WithArgs(name).Resolve(), DashTheme.TextDim);
        StartTask(async () =>
        {
            var opened = await PublishedWorlds.OpenAsync(worldId);
            await WorldContext.ToWorld();
            _hosting = false;
            if (IsDestroyed)
                return;
            if (opened.World != null)
                SetStatus(HostedWord.WithArgs(name).Resolve(), DashTheme.TextDim);
            else
                SetStatus(PublishedWorldWords.Problem(opened.Code, opened.Message), DashTheme.Warning);
            _dataDirty = true;
            MarkDirty();
        });
    }

    private void HostDetailWorldAs()
    {
        if (_detailWorld is not { } info)
            return;
        Enum.TryParse<WorldMode>(info.ModeLock ?? info.Version?.Mode, ignoreCase: true, out var mode);
        OpenHostAs(new WorldHostTarget(info.Name, mode) { WorldId = info.Id, PictureHash = info.ThumbnailHash });
    }

    private void ManageDetailWorld()
    {
        if (_detailWorld is not { } info)
            return;
        ShowPublishPage(info.Name);
        _publishPage.OpenForWorld(info, PublishedWorldDoor.OpenHere(info.Id));
    }

    private void ToggleReport()
    {
        if (_detailWorld is not { } info)
            return;
        if (_reportForm.IsOpen)
            _reportForm.Close();
        else
            _reportForm.Open(info.Id);
    }

    private void PublishDetailWorld()
    {
        if (_worldsByKey.TryGetValue(_detailKey, out var world) && world != null)
            OpenPublishForWorld(world);
    }

    private void ShowPublishPage(string name)
    {
        if (_focus == FieldFocus.Query)
            SetFieldFocus(FieldFocus.None);
        _detailKind = DetailKind.None;
        _detailKey = string.Empty;
        _strip.Clear();
        _page = Page.Publish;
        BrowserParts.SetText(_backName, BrowserParts.Truncate(PublishHeading(name).Resolve(), 40));
        ApplyPageVisibility();
        MarkDirty();
    }

    public void OpenPublishForEntry(InventoryEntry entry) => OpenPublishForItem(entry.Id, entry.Name, entry.ThumbnailHash);

    public void OpenPublishForItem(string itemId, string name, string? picture)
    {
        _ = ContentSlot;
        if (!Lumora.Core.Inventory.IsSignedIn)
        {
            SetStatus(PublishedWorldWords.SignedOut.Resolve(), DashTheme.Warning);
            return;
        }
        World? here = null;
        var manager = Manager;
        if (manager != null)
        {
            foreach (var world in manager.Worlds)
            {
                if (world != null && !world.IsDestroyed && world.IsAuthority && world.SavedItemId == itemId)
                    here = world;
            }
        }
        ShowPublishPage(name);
        _publishPage.OpenForSave(itemId, name, picture, here);
    }

    public void OpenManageForWorld(string worldId)
    {
        _ = ContentSlot;
        if (PublishedWorldLookup.Read(worldId)?.World is not { CanEdit: true } info)
        {
            SetStatus(PublishPage.NotOwner.Resolve(), DashTheme.Warning);
            return;
        }
        ShowPublishPage(info.Name);
        _publishPage.OpenForWorld(info, PublishedWorldDoor.OpenHere(info.Id));
    }

    public void OpenHostAs(WorldHostTarget target)
    {
        _ = ContentSlot;
        if (_focus == FieldFocus.Query)
            SetFieldFocus(FieldFocus.None);
        _detailKind = DetailKind.None;
        _detailKey = string.Empty;
        _strip.Clear();
        _page = Page.HostAs;
        BrowserParts.SetText(_backName, BrowserParts.Truncate(HostAsHeading(target.Name).Resolve(), 40));
        ApplyPageVisibility();
        _hostAsPage.Open(target);
        MarkDirty();
    }

    // opens the dash on this screen from anywhere, then runs the rest on the dash's thread
    public static void InDash(Action<WorldsScreen> then)
    {
        var dash = UserspaceDashboard.LocalInstance;
        var world = dash?.World;
        if (dash == null || world == null || world.IsDisposed)
            return;
        world.RunSynchronously(() =>
        {
            if (dash.IsDestroyed)
                return;
            dash.Open();
            var board = dash.Dashboard;
            if (board == null)
                return;
            foreach (var screen in board.Screens)
            {
                if (screen is not WorldsScreen worlds)
                    continue;
                board.SwitchTo(worlds);
                then(worlds);
                return;
            }
        });
    }

    // only for a world from your own save or one of your published worlds
    public bool OpenPublishForWorld(World world)
    {
        _ = ContentSlot;
        var account = Lumora.Core.InventorySync.Account;
        if (!string.IsNullOrEmpty(world.SavedItemId) && world.SavedItemAccount == account)
        {
            ShowPublishPage(world.SavedItemName ?? WorldDisplayName(world));
            _publishPage.OpenForSave(world.SavedItemId!, world.SavedItemName ?? WorldDisplayName(world), null, world);
            return true;
        }
        if (!string.IsNullOrEmpty(world.PublishedWorldId) && PublishedWorldLookup.Read(world.PublishedWorldId!)?.World is { CanEdit: true } info)
        {
            ShowPublishPage(info.Name);
            _publishPage.OpenForWorld(info, world);
            return true;
        }
        SetStatus((string.IsNullOrEmpty(world.PublishedWorldId) ? PublishPage.NeedsSave : PublishPage.NotOwner).Resolve(), DashTheme.Warning);
        return false;
    }

    private void SyncLiveDetail()
    {
        HidePublishedActions();
        string groupKey = _detailKey.Substring("live|".Length);
        _groupsByKey.TryGetValue(groupKey, out var group);
        bool live = group != null && group.Sessions.Count > 0;

        if (!live)
        {
            for (int i = 0; i < _openWorlds.Count; i++)
            {
                if (WorldGroup.NormalizeName(WorldDisplayName(_openWorlds[i])) != groupKey)
                    continue;
                _detailKey = KeyForWorld(_openWorlds[i]);
                _detailKind = DetailKind.Open;
                SyncOpenDetail();
                return;
            }
        }

        string name = group?.DisplayName ?? groupKey;
        BrowserParts.SetText(_backName, BrowserParts.Truncate(name, 36));

        WorldMode? mode = null;
        string description = string.Empty;
        var hosts = new List<string>();
        int users = 0;
        int maxUsers = 0;
        bool anyInternet = false;
        string? base64 = null;
        string? thumbnailUrl = null;
        if (live)
        {
            for (int i = 0; i < group!.Sessions.Count; i++)
            {
                var entry = group.Sessions[i];
                if (mode == null && WorldGroup.TryReadMode(entry.Tags, out var read))
                    mode = read;
                if (description.Length == 0 && !string.IsNullOrWhiteSpace(entry.Description))
                    description = entry.Description;
                if (!string.IsNullOrEmpty(entry.HostUsername) && !hosts.Contains(entry.HostUsername))
                    hosts.Add(entry.HostUsername);
                users += entry.ActiveUsers;
                maxUsers += entry.MaxUsers;
                anyInternet |= entry.Source == SessionSource.Internet;
                base64 ??= entry.ThumbnailBase64;
                if (string.IsNullOrEmpty(thumbnailUrl)) thumbnailUrl = entry.ThumbnailUrl;
            }
        }

        _heroArt.SetPlaceholder(mode, name);
        _heroArt.SetTexture(OfferThumbnail(_detailKey, base64, thumbnailUrl));
        ApplyDetailChips(mode, (anyInternet ? WorldsLocale.Internet : WorldsLocale.Local).Resolve(),
            live ? WorldsLocale.SessionUsers(users, maxUsers).Resolve() : null, live && GroupIsMature(group!));
        SetDetailDescription(description);
        _friendScratch.Clear();
        if (live && FriendsIn(group!) is { } here)
            _friendScratch.AddRange(here);
        _detailFriends.Apply(_friendScratch, _facesLanded);
        BrowserParts.SetText(_detailFacts, (live
            ? (hosts.Count == 0 ? NoHostName : HostedBy(string.Join(", ", hosts)))
            : NoLongerHosted).Resolve());

        BrowserParts.SetActive(_sessionsHeaderSlot, true);
        _strip.SetActive(true);
        _strip.Apply(live ? group!.Sessions : (IReadOnlyList<SessionListEntry>)Array.Empty<SessionListEntry>());
        BrowserParts.SetText(_sessionsHeader, SessionsHeading(live ? group!.Sessions.Count : 0).Resolve());

        // until a session is picked by hand, default to the one a friend is in
        if (live && !_detailPicked)
        {
            for (int i = 0; i < group!.Sessions.Count; i++)
            {
                string id = group.Sessions[i].SessionId;
                if (_friends.In(id).Count == 0)
                    continue;
                if (!string.Equals(_strip.SelectedId, id, StringComparison.OrdinalIgnoreCase))
                    _strip.Select(id, notify: false);
                break;
            }
        }

        // primary joins the strips selection, defaults to the fullest session with room via WorldGroup.Preferred
        var target = _strip.Selected?.Entry ?? group?.Preferred;
        ApplyListedPeople(target);
        _primaryAction = target != null ? () => JoinSession(target) : null;
        _detailPrimary.SetLabel((target != null && !target.HasSpace ? ActionFull : ActionJoin).Resolve());
        _detailPrimary.SetEnabled(target != null && target.HasSpace);
        _detailSecondary.SetActive(false);
        SyncLinkActions(target);
    }

    private void ApplyListedPeople(SessionListEntry? session)
    {
        if (session == null)
        {
            _detailPeople.ApplyListed(Array.Empty<string>(), 0);
            return;
        }
        var social = Lumora.Core.Engine.Current?.Social;
        var names = session.UserList;
        var shown = new List<string>(names.Count);
        var here = _friends.In(session.SessionId);
        foreach (var name in names)
        {
            if (IsHiddenFriend(social, here, name))
                continue;
            shown.Add(name);
        }
        _detailPeople.ApplyListed(shown, System.Math.Max(session.ActiveUsers, names.Count));
    }

    private static bool IsHiddenFriend(ISocialService? social, IReadOnlyList<FriendInfo> here, string name)
    {
        if (social == null)
            return false;
        for (int i = 0; i < here.Count; i++)
        {
            if (string.Equals(here[i].Username, name, StringComparison.OrdinalIgnoreCase))
                return false;
        }
        foreach (var friend in social.Friends)
        {
            if (string.Equals(friend.Username, name, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private void SyncOpenDetail()
    {
        _worldsByKey.TryGetValue(_detailKey, out var world);
        if (world == null || world.IsDestroyed)
        {
            GoBack();
            return;
        }
        HidePublishedActions();
        // only when the world is yours to save and not the home
        _detailPublish.SetActive(world.IsAuthority && !WorldManager.IsLocalHome(world)
            && (string.IsNullOrEmpty(world.PublishedWorldId) ? !string.IsNullOrEmpty(world.SavedItemId)
                : PublishedWorldLookup.Read(world.PublishedWorldId!)?.World?.CanEdit == true));

        var manager = Manager;
        bool focused = ReferenceEquals(world, manager?.FocusedWorld);
        bool running = world.State == World.WorldState.Running;
        bool loading = !running || world.IsSessionStartPending;
        string name = WorldDisplayName(world);

        BrowserParts.SetText(_backName, BrowserParts.Truncate(name, 36));
        _heroArt.SetPlaceholder(world.Mode, name);
        _heroArt.SetTexture(OfferThumbnail(_detailKey, world.PreviewThumbnailBase64));

        var access = world.Configuration?.AccessLevel.Value;
        ApplyDetailChips(world.Mode, (world.IsAuthority ? HostingWordShort : GuestWord).Resolve(),
            UsersWord(world.GetAllUsers().Count).Resolve(), IsMature(world));
        SetDetailDescription(world.Session?.Metadata?.Description);
        _friendScratch.Clear();
        if (FriendsIn(world) is { } here)
            _friendScratch.AddRange(here);
        _detailFriends.Apply(_friendScratch, _facesLanded);
        _detailPeople.Apply(world);

        var facts = new List<string>(4);
        var host = world.Session?.Metadata?.HostUsername;
        if (!string.IsNullOrWhiteSpace(host)) facts.Add(HostedBy(host).Resolve());
        if (!running || world.IsLoading)
            facts.Add(world.LoadStateDescription.Resolve());
        if (access.HasValue)
            facts.Add(AccessLabels.Label(access.Value).Resolve());
        if (focused)
            facts.Add(YouAreHere.Resolve());
        BrowserParts.SetText(_detailFacts, facts.Count == 0 ? OpenFact.Resolve() : string.Join(" · ", facts));

        BrowserParts.SetActive(_sessionsHeaderSlot, false);
        _strip.SetActive(false);

        var captured = world;
        _primaryAction = () => FocusWorld(captured);
        _detailPrimary.SetLabel((focused ? CurrentWord : loading ? LoadingWord : ActionFocus).Resolve());
        _detailPrimary.SetEnabled(!focused && !loading);

        // closing the focused world needs somewhere to go so the button only shows when a fallback exists, see CloseWorld
        bool closable = !WorldManager.IsLocalHome(world) && FindFallbackWorld(world) != null;
        _detailSecondary.SetActive(closable);
        _secondaryAction = closable ? () => CloseWorld(captured) : null;
        SyncLinkActionsForWorld(captured);
    }

    // WORLD LINKS

    private void SyncLinkActions(SessionListEntry? target)
    {
        var into = Lumora.Core.Engine.Current?.WorldManager?.FocusedWorld;
        bool spawnable = WorldLink.CanSpawnIn(into, out var spawnReason);
        bool shareable = WorldLink.CanShareSession(target, out var shareReason);
        bool ready = target != null && spawnable && shareable;
        string? reason = spawnable ? shareReason : spawnReason;

        var entry = target;
        var world = into;
        _detailOrb.SetActive(true);
        _detailPortal.SetActive(true);
        _detailOrb.SetEnabled(target != null);
        _detailPortal.SetEnabled(target != null);
        ShowLinkHint(ready ? null : reason);
        // stays clickable when refused so the click shows the reason
        _orbAction = ready
            ? () => SpawnOrbForSession(world!, entry!)
            : () => SetStatus(reason ?? NothingToLink.Resolve(), DashTheme.Warning);
        _portalAction = ready
            ? () => DropPortalForSession(world!, entry!)
            : () => SetStatus(reason ?? NothingToLink.Resolve(), DashTheme.Warning);
    }

    private void SyncLinkActionsForWorld(World target)
    {
        var into = Lumora.Core.Engine.Current?.WorldManager?.FocusedWorld;
        bool spawnable = WorldLink.CanSpawnIn(into, out var spawnReason);
        bool shareable = WorldLink.CanShareSession(target, out var shareReason);
        bool ready = spawnable && shareable;
        string? reason = spawnable ? shareReason : spawnReason;

        var world = into;
        _detailOrb.SetActive(true);
        _detailPortal.SetActive(true);
        _detailOrb.SetEnabled(true);
        _detailPortal.SetEnabled(true);
        ShowLinkHint(ready ? null : reason);
        _orbAction = ready
            ? () => SpawnOrbForWorld(world!, target)
            : () => SetStatus(reason ?? NothingToLink.Resolve(), DashTheme.Warning);
        _portalAction = ready
            ? () => DropPortalForWorld(world!, target)
            : () => SetStatus(reason ?? NothingToLink.Resolve(), DashTheme.Warning);
    }

    private void ShowLinkHint(string? reason)
    {
        bool show = !string.IsNullOrEmpty(reason);
        BrowserParts.SetActive(_detailLinkHintRow, show);
        BrowserParts.SetText(_detailLinkHint, show ? LinkHint(reason!).Resolve() : string.Empty);
    }

    private void SpawnOrbForSession(World into, SessionListEntry entry)
    {
        bool queued = WorldOrb.SpawnForSession(into, entry, out var reason);
        ReportLink(queued, "orb", entry.Name, reason);
    }

    private void SpawnOrbForWorld(World into, World target)
    {
        bool queued = WorldOrb.SpawnForWorld(into, target, out var reason);
        ReportLink(queued, "orb", WorldDisplayName(target), reason);
    }

    private void DropPortalForSession(World into, SessionListEntry entry)
    {
        bool queued = WorldPortal.Drop(into, entry, into.LocalUser, out var reason);
        ReportLink(queued, "portal", entry.Name, reason);
    }

    private void DropPortalForWorld(World into, World target)
    {
        bool queued = WorldPortal.DropForWorld(into, target, into.LocalUser, out var reason);
        ReportLink(queued, "portal", WorldDisplayName(target), reason);
    }

    // what is the select word orb or portal
    private void ReportLink(bool spawned, string what, string? name, string? reason)
    {
        var label = string.IsNullOrEmpty(name) ? ThatWorld : LocaleText.Plain(name);
        if (spawned)
            SetStatus(LinkPlaced(what, label).Resolve(), DashTheme.TextDim);
        else
            SetStatus(LinkFailed(what, reason != null ? LocaleText.Plain(reason) : LinkRefused).Resolve(), DashTheme.Warning);
    }

    private static bool GroupIsMature(WorldGroup group)
    {
        for (int i = 0; i < group.Sessions.Count; i++)
        {
            if (group.Sessions[i].Mature)
                return true;
        }
        return false;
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

    private void ApplyDetailChips(WorldMode? mode, string? source, string? users, bool mature)
    {
        BrowserParts.SetActive(_detailMatureChip.Root, mature);
        if (mode.HasValue)
        {
            var tint = DashTheme.ModeTint(mode.Value);
            _detailModeChip.Set(WorldsLocale.Mode(mode.Value).Resolve(),
                new color(tint.r, tint.g, tint.b, 0.85f), DashTheme.OnAccent);
        }
        BrowserParts.SetActive(_detailModeChip.Root, mode.HasValue);

        if (!string.IsNullOrEmpty(source))
            _detailSourceChip.Set(source!, DashTheme.Field, DashTheme.TextDim);
        BrowserParts.SetActive(_detailSourceChip.Root, !string.IsNullOrEmpty(source));

        if (!string.IsNullOrEmpty(users))
            _detailUsersChip.Set(users!, DashTheme.Field, DashTheme.TextDim);
        BrowserParts.SetActive(_detailUsersChip.Root, !string.IsNullOrEmpty(users));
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
        CloseDetail();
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

    private void JoinSession(SessionListEntry entry)
    {
        var manager = Manager;
        var url = entry?.JoinUrl;
        if (manager == null || url == null)
            return;

        var loader = Lumora.Core.Engine.Current?.WorldLoadingService;
        if (loader != null && loader.IsLoading)
        {
            SetStatus(JoinBusy(loader.CurrentOperation?.WorldName ?? string.Empty).Resolve(),
                DashTheme.Warning);
            return;
        }

        string name = string.IsNullOrEmpty(entry!.Name) ? url.Host : entry.Name;
        SetStatus(Joining(name).Resolve(), DashTheme.TextDim);

        // focus only after Running so failed or partial joins cannot leave the view on an unusable world - xlinka
        if (loader != null)
        {
            loader.JoinSessionAsync(name, entry.AllJoinUrls, focusWhenReady: true, listedWorldId: entry.ListedWorldId);
            _dataDirty = true;
            return;
        }

        // fallback if the loading service isn't up yet
        ushort port = url.Port > 0 ? (ushort)url.Port : (ushort)0;
        var world = manager.JoinSession(name, url.Host, port);
        if (world != null)
            manager.SwitchToWorld(world);
        _dataDirty = true;
    }


    private void BuildCreatePage(Slot pages)
    {
        _createPage = BrowserParts.Child(pages, "Create");
        // action stays visible in a short window. only the form scrolls, the template strip scrolls sideways on its
        // own, options wrap to the width
        const float footerHeight = 40f;
        var viewport = SettingsUI.Fill(_createPage, "Viewport", 0f, footerHeight + DashTheme.Gap,
            DashScrollbar.Width + DashTheme.Gap, 0f);
        viewport.AttachComponent<Mask>().ShowShape.Value = false;
        var pageScroll = viewport.AttachComponent<ScrollRect>();
        pageScroll.ScrollSensitivity.Value = new float2(1f, 1f);
        var form = viewport.AddSlot("Form");
        var formRect = form.AttachComponent<RectTransform>();
        // top-pinned full-width strip, ScrollContentSizer writes its height, ScrollRect owns its position
        formRect.AnchorMin.Value = new float2(0f, 1f);
        formRect.AnchorMax.Value = new float2(1f, 1f);
        formRect.OffsetMin.Value = new float2(0f, -100f);
        formRect.OffsetMax.Value = float2.Zero;
        _createSizer = form.AttachComponent<ScrollContentSizer>();
        pageScroll.Content.Target = formRect;
        _createScrollbar = DashScrollbar.OnRightEdge(_createPage, 0f, 0f, footerHeight + DashTheme.Gap);
        _createScrollbar.Bind(pageScroll, SettingsUI.Rect(viewport), formRect, MarkDirty);
        var column = form.AttachComponent<VerticalLayout>();
        column.Spacing.Value = DashTheme.Gap;
        column.PaddingRight.Value = 2f;
        column.StretchWidth.Value = true;
        column.StretchHeight.Value = false;

        FormLabel(form, "TEMPLATE", WorldsLocale.CreateTemplate);
        var strip = form.AddSlot("Templates");
        strip.AttachComponent<RectTransform>();
        BrowserParts.Height(strip, TemplateCardHeight);
        strip.AttachComponent<Mask>().ShowShape.Value = false;
        var stripScroll = strip.AttachComponent<ScrollRect>();
        // cards act on release so a drag only slides the strip. horizontal strip, so the wheel scrolls sideways too
        stripScroll.RowsActOnRelease.Value = true;
        stripScroll.WheelScrollsHorizontal.Value = true;
        stripScroll.ScrollSensitivity.Value = new float2(1f, 4f);
        var templates = strip.AddSlot("Cards");
        var cardsRect = templates.AttachComponent<RectTransform>();
        int templateCount = WorldTemplates.AvailableTemplates.Count;
        cardsRect.AnchorMin.Value = new float2(0f, 0f);
        cardsRect.AnchorMax.Value = new float2(0f, 1f);
        cardsRect.OffsetMin.Value = float2.Zero;
        cardsRect.OffsetMax.Value = new float2(templateCount * TemplateCardWidth + MathF.Max(0, templateCount - 1) * DashTheme.Gap, 0f);
        var cardRow = templates.AttachComponent<HorizontalLayout>();
        cardRow.Spacing.Value = DashTheme.Gap;
        cardRow.StretchWidth.Value = false;
        cardRow.StretchHeight.Value = true;
        stripScroll.Content.Target = cardsRect;
        foreach (var template in WorldTemplates.AvailableTemplates)
        {
            var captured = template;
            var card = new WorldCard(_parts, templates, template, TemplateCardWidth, TemplateCardHeight);
            card.Activate = () => SelectTemplate(captured);
            _templateCards[template] = card;
        }

        FormLabel(form, "NAME", CreateName);
        var nameRow = form.AddSlot("Name");
        nameRow.AttachComponent<RectTransform>();
        nameRow.AttachComponent<DrawBatchRoot>();
        BrowserParts.Height(nameRow, DashTheme.ControlHeight);
        _newWorldNameInput = DashTextField.Attach(nameRow, _parts.Regular, DashTheme.FontBody, string.Empty,
            DashTextField.WorldNameLength);
        // the filter box is this screen's own typing, one keyboard owner at a time
        _newWorldNameInput.EditingStarted += _ => SetFieldFocus(FieldFocus.None);
        _newWorldNameInput.EditingFinished += (_, _) => HostWorld();

        _hostForRow = form.AddSlot("HostFor");
        _hostForRow.AttachComponent<RectTransform>();
        BrowserParts.Height(_hostForRow, FormGroupHeight);
        var hostForLayout = _hostForRow.AttachComponent<HorizontalLayout>();
        hostForLayout.Spacing.Value = DashTheme.GapLarge;
        hostForLayout.StretchWidth.Value = false;
        hostForLayout.StretchHeight.Value = false;
        var hostForPills = FormGroup(_hostForRow, "HostForGroup",
            LocaleText.Plain(HostForGroups.Label.Resolve().ToUpperInvariant()), HostPillWidth, out _);
        _hostForPill = _parts.AddButton(hostForPills, HostForGroups.Nobody.Resolve(), HostPillWidth,
            DashTheme.ControlHeight, DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.SurfacePressed,
            DashTheme.TextDim, BrowserParts.Weight.Semibold, CycleHostGroup);
        BrowserParts.SetActive(_hostForRow, false);

        var options = form.AddSlot("Options");
        options.AttachComponent<RectTransform>();
        var optionsLayout = options.AttachComponent<WrapLayout>();
        optionsLayout.Spacing.Value = DashTheme.GapLarge;
        optionsLayout.LineSpacing.Value = DashTheme.Gap;
        optionsLayout.RowAlignment.Value = LayoutAlignment.Start;

        var modeRow = options.AddSlot("Mode");
        modeRow.AttachComponent<RectTransform>();
        BrowserParts.Size(modeRow, GroupWidth(ModeLabels()), FormGroupHeight + DashTheme.Gap + FormLabelHeight);
        var modeLayout = modeRow.AttachComponent<VerticalLayout>();
        modeLayout.Spacing.Value = DashTheme.Gap;
        modeLayout.StretchWidth.Value = true;
        modeLayout.StretchHeight.Value = false;
        var modeGroup = FormGroup(modeRow, "MODE", WorldsLocale.CreateMode, GroupWidth(ModeLabels()));
        foreach (WorldMode mode in Enum.GetValues<WorldMode>())
        {
            var captured = mode;
            string label = WorldsLocale.Mode(mode).Resolve();
            var pill = _parts.AddButton(modeGroup, label, PillWidth(label), DashTheme.ControlHeight,
                DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.SurfacePressed, DashTheme.TextDim,
                BrowserParts.Weight.Semibold, () => SelectMode(captured));
            _modePills.Add((mode, pill));
        }

        var hintSlot = modeRow.AddSlot("ModeHint");
        hintSlot.AttachComponent<RectTransform>();
        BrowserParts.Height(hintSlot, FormLabelHeight);
        _modeHint = _parts.Label(hintSlot, ModeHint(_mode), DashTheme.FontSmall, DashTheme.TextMuted,
            BrowserParts.Weight.Regular);

        var accessGroup = FormGroup(options, "WHO CAN JOIN", WorldsLocale.CreateAccess,
            GroupWidth(AccessLevelLabels()), out _accessGroupSlot);
        foreach (var level in AccessLabels.Offered(hostedForGroup: false))
        {
            var captured = level;
            string label = AccessLabels.Label(level).Resolve();
            var pill = _parts.AddButton(accessGroup, label, PillWidth(label), DashTheme.ControlHeight,
                DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.SurfacePressed, DashTheme.TextDim,
                BrowserParts.Weight.Semibold, () => SelectAccess(captured));
            _accessPills.Add((level, pill));
        }

        // Group+ matches members only until contacts exist, so not offered -xlinka
        var groupAccess = FormGroup(options, "GROUP ACCESS", WorldsLocale.CreateAccess,
            GroupWidth(GroupAccessLabels()), out _groupAccessSlot);
        foreach (bool membersOnly in new[] { true, false })
        {
            var captured = membersOnly;
            string label = GroupAccessLabel(membersOnly);
            var pill = _parts.AddButton(groupAccess, label, PillWidth(label), DashTheme.ControlHeight,
                DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.SurfacePressed, DashTheme.TextDim,
                BrowserParts.Weight.Semibold, () => SelectGroupAccess(captured));
            _groupAccessPills.Add((membersOnly, pill));
        }
        BrowserParts.SetActive(_groupAccessSlot, false);

        FormLabel(form, "MAX USERS", CreateMaxUsers);
        var sliderRow = form.AddSlot("MaxUsers");
        sliderRow.AttachComponent<RectTransform>();
        BrowserParts.Height(sliderRow, DashTheme.ControlHeight);
        var sliderLayout = sliderRow.AttachComponent<HorizontalLayout>();
        sliderLayout.Spacing.Value = DashTheme.Gap;
        sliderLayout.StretchWidth.Value = false;
        sliderLayout.StretchHeight.Value = true;
        var sliderBuilder = new UIBuilder(sliderRow);
        sliderBuilder.Font(_parts.Regular)
            .TextColor(DashTheme.Text)
            .ForegroundColor(DashTheme.Accent)
            .BackgroundColor(DashTheme.Field)
            .FontSize(DashTheme.FontBody)
            .MinWidth(200f)
            .PreferredWidth(420f)
            .FlexibleWidth(1f);
        Text? valueLabel = null;
        var slider = sliderBuilder.Slider(_maxUsers, 1f, 64f, (_, v) =>
        {
            _maxUsers = (int)MathF.Round(v);
            BrowserParts.SetText(valueLabel, _maxUsers.ToString());
        });
        var sliderElement = BrowserParts.Height(slider.Slot, DashTheme.ControlHeight);
        sliderElement.MinWidth.Value = 120f;
        sliderElement.PreferredWidth.Value = 420f;
        sliderElement.FlexibleWidth.Value = 1f;
        var valueSlot = sliderRow.AddSlot("Value");
        valueSlot.AttachComponent<RectTransform>();
        BrowserParts.Size(valueSlot, 56f, DashTheme.ControlHeight);
        valueLabel = _parts.Label(valueSlot, _maxUsers.ToString(), DashTheme.FontBody, DashTheme.Text,
            BrowserParts.Weight.Semibold, TextHorizontalAlignment.Right);

        _createMature = new MatureSwitchRow(_parts, form, MarkDirty);

        var createRow = _createPage.AddSlot("CreateRow");
        BrowserParts.PinBottom(createRow.AttachComponent<RectTransform>(), 0f, footerHeight);
        var createLayout = createRow.AttachComponent<HorizontalLayout>();
        createLayout.Spacing.Value = DashTheme.GapLarge;
        createLayout.StretchWidth.Value = false;
        createLayout.StretchHeight.Value = false;
        var create = Keyed(_parts.AddButton(createRow, WorldsLocale.CreateHost.Resolve(), 176f, 40f, DashTheme.Accent,
            DashTheme.AccentHover, DashTheme.AccentPressed, DashTheme.OnAccent,
            BrowserParts.Weight.Semibold, HostWorld), WorldsLocale.CreateHost);
        create.Text.Size.Value = DashTheme.FontBody;
        var statusSlot = createRow.AddSlot("Status");
        statusSlot.AttachComponent<RectTransform>();
        BrowserParts.Flex(statusSlot, 1f, 0f);
        BrowserParts.Height(statusSlot, 40f);
        _createStatus = _parts.Label(statusSlot, CreateHint.Resolve(),
            DashTheme.FontSmall, DashTheme.TextMuted, BrowserParts.Weight.Regular);
        _createStatus.WordWrap.Value = true;

        _createPage.ActiveSelf.Value = false;
        SelectTemplate(_template);
        SelectAccess(_access);
        SelectGroupAccess(_groupMembersOnly);
        ApplyHostForRow();
        UpdateNewWorldNameLabel();
    }

    // empty name = templates name, or the groups when one is picked. an unnamed group world is that groups, not "Local"
    private string DefaultWorldName()
    {
        var picked = SelectedHostGroup;
        return picked.HasValue && picked.Value.Name.Length > 0
            ? HostForGroups.DefaultWorldName(picked.Value.Name).Resolve()
            : PrettyTemplate(_template);
    }

    private static List<string> GroupAccessLabels()
        => new() { GroupAccessLabel(true), GroupAccessLabel(false) };

    private static string GroupAccessLabel(bool membersOnly) => AccessLabels.GroupLabel(membersOnly).Resolve();


    // Lato at FontSmall is about 5.6 units a character plus 26 of pill padding -xlinka
    private static float PillWidth(string label) => MathF.Max(76f, label.Length * 5.6f + 26f);

    private static float GroupWidth(IReadOnlyList<string> labels)
    {
        float total = 0f;
        for (int i = 0; i < labels.Count; i++)
            total += PillWidth(labels[i]) + PillGap;
        return total > 0f ? total - PillGap : 0f;
    }

    private static List<string> ModeLabels()
    {
        var labels = new List<string>();
        foreach (WorldMode mode in Enum.GetValues<WorldMode>())
            labels.Add(WorldsLocale.Mode(mode).Resolve());
        return labels;
    }

    private static List<string> AccessLevelLabels()
    {
        var labels = new List<string>();
        foreach (var level in AccessLabels.Offered(hostedForGroup: false))
            labels.Add(AccessLabels.Label(level).Resolve());
        return labels;
    }

    private void FormLabel(Slot parent, string name, in LocaleText text)
    {
        var slot = parent.AddSlot(name);
        slot.AttachComponent<RectTransform>();
        BrowserParts.Height(slot, FormLabelHeight);
        LocaleTextRegistry.Bind(_parts.Label(slot, string.Empty, DashTheme.FontLabel, DashTheme.TextMuted, BrowserParts.Weight.Semibold), in text);
    }

    private Slot FormGroup(Slot parent, string name, in LocaleText label, float width) => FormGroup(parent, name, label, width, out _);

    // returns the whole group, hiding only the pills leaves a headed empty column -xlinka
    private Slot FormGroup(Slot parent, string name, in LocaleText label, float width, out Slot group)
    {
        group = parent.AddSlot(name);
        group.AttachComponent<RectTransform>();
        BrowserParts.Size(group, width, FormGroupHeight);
        var column = group.AttachComponent<VerticalLayout>();
        column.Spacing.Value = PillGap;
        column.StretchWidth.Value = true;
        column.StretchHeight.Value = false;

        FormLabel(group, "Label", label);

        var pills = group.AddSlot("Pills");
        pills.AttachComponent<RectTransform>();
        BrowserParts.Height(pills, DashTheme.ControlHeight);
        var row = pills.AttachComponent<HorizontalLayout>();
        row.Spacing.Value = PillGap;
        row.StretchWidth.Value = false;
        row.StretchHeight.Value = false;
        return pills;
    }

    private void SelectTemplate(string template)
    {
        _template = template;
        // templates can be social-only, the mode list follows the template and preselects its default
        var allowed = WorldTemplates.AllowedModes(template);
        bool stillAllowed = false;
        for (int i = 0; i < allowed.Count; i++)
            stillAllowed |= allowed[i] == _mode;
        if (!stillAllowed)
            _mode = WorldTemplates.DefaultMode(template);

        foreach (var pair in _templateCards)
        {
            var modes = WorldTemplates.AllowedModes(pair.Key);
            var labels = new List<string>(modes.Count);
            for (int i = 0; i < modes.Count; i++)
                labels.Add(WorldsLocale.Mode(modes[i]).Resolve());
            pair.Value.Apply(PrettyTemplate(pair.Key), string.Join(" · ", labels),
                WorldTemplates.DefaultMode(pair.Key), null, pair.Key == template);
            pair.Value.ApplyArt(null);
        }

        for (int i = 0; i < _modePills.Count; i++)
        {
            var entry = _modePills[i];
            bool allowedHere = false;
            for (int j = 0; j < allowed.Count; j++)
                allowedHere |= allowed[j] == entry.mode;
            entry.pill.SetActive(allowedHere);
        }
        PaintModePills();
        UpdateNewWorldNameLabel();
        MarkDirty();
    }

    private void SelectMode(WorldMode mode)
    {
        _mode = mode;
        BrowserParts.SetText(_modeHint, ModeHint(mode));
        PaintModePills();
        MarkDirty();
    }

    private void PaintModePills()
    {
        for (int i = 0; i < _modePills.Count; i++)
            PaintSelectable(_modePills[i].pill, _modePills[i].mode == _mode);
    }

    // pill fill belongs to its StateTint, repaint selection through the driver
    private static void PaintSelectable(PillButton pill, bool selected)
    {
        if (selected)
            pill.SetPaint(DashTheme.Accent, DashTheme.AccentHover, DashTheme.AccentPressed, DashTheme.OnAccent);
        else
            pill.SetPaint(DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.SurfacePressed, DashTheme.TextDim);
    }

    private void SelectAccess(World.WorldAccessLevel level)
    {
        _access = level;
        for (int i = 0; i < _accessPills.Count; i++)
            PaintSelectable(_accessPills[i].pill, _accessPills[i].level == _access);
        MarkDirty();
    }

    // default join level changed since the form took it, take the new one
    private void FollowDefaultAccess()
    {
        var level = EngineSettings.DefaultJoinLevel;
        if (level == _accessDefault)
            return;
        _accessDefault = level;
        SelectAccess(level);
    }

    private void SelectGroupAccess(bool membersOnly)
    {
        _groupMembersOnly = membersOnly;
        for (int i = 0; i < _groupAccessPills.Count; i++)
            PaintSelectable(_groupAccessPills[i].pill, _groupAccessPills[i].membersOnly == _groupMembersOnly);
        MarkDirty();
    }

    // HOST FOR

    private void CycleHostGroup()
    {
        if (_hostGroups.Count == 0)
            return;
        _hostGroupIndex = (_hostGroupIndex + 1) % (_hostGroups.Count + 1);
        // each group starts on its own access tier
        if (SelectedHostGroup is { } picked)
            SelectGroupAccess(picked.MembersOnly);
        ApplyHostForRow();
        UpdateNewWorldNameLabel();
        MarkDirty();
    }

    private HostGroupOption? SelectedHostGroup
        => _hostGroupIndex > 0 && _hostGroupIndex <= _hostGroups.Count ? _hostGroups[_hostGroupIndex - 1] : null;

    private void ApplyHostForRow()
    {
        if (_hostForRow == null || _hostForRow.IsDestroyed)
            return;

        bool any = _hostGroups.Count > 0;
        if (!any)
            _hostGroupIndex = 0;
        BrowserParts.SetActive(_hostForRow, any);

        var picked = SelectedHostGroup;
        if (_hostForPill != null)
        {
            _hostForPill.SetLabel(picked.HasValue
                ? BrowserParts.Truncate(picked.Value.Name, 24)
                : HostForGroups.Nobody.Resolve());
            PaintSelectable(_hostForPill, picked.HasValue);
        }

        BrowserParts.SetActive(_accessGroupSlot, !picked.HasValue);
        BrowserParts.SetActive(_groupAccessSlot, picked.HasValue);
    }

    // just names for a pill, the worlds door reads the HOST's roster never this -xlinka
    private void EnsureHostGroups()
    {
        if (_hostGroupsFetching || _hostGroupsLoaded || !HostForGroups.SignedIn)
            return;

        _hostGroupsFetching = true;
        var world = World;
        StartTask(async () =>
        {
            var options = await HostForGroups.FetchAsync();
            await WorldContext.ToWorld();
            _hostGroupsFetching = false;
            if (IsDestroyed)
                return;
            _hostGroupsLoaded = true;
            MergeHostGroups(options);
            ApplyHostForRow();
            UpdateNewWorldNameLabel();
            MarkDirty();
        });
    }

    private void MergeHostGroups(List<HostGroupOption> options)
    {
        string selected = SelectedHostGroup?.Id ?? string.Empty;
        _hostGroups.Clear();
        for (int i = 0; i < options.Count; i++)
            _hostGroups.Add(options[i]);
        _hostGroupIndex = 0;
        if (selected.Length == 0)
            return;
        for (int i = 0; i < _hostGroups.Count; i++)
        {
            if (string.Equals(_hostGroups[i].Id, selected, StringComparison.Ordinal))
            {
                _hostGroupIndex = i + 1;
                return;
            }
        }
    }

    // the New World widget lands here, this page replaced the old Home screen dialog - xlinka
    public void OpenNewWorld()
    {
        // reading ContentSlot builds a never-shown screen, without it every field is null
        _ = ContentSlot;
        OpenCreate();
    }

    public void OpenCreateForGroup(GroupHosting group, string groupName, string worldName, WorldMode mode)
    {
        if (group == null || string.IsNullOrEmpty(group.GroupId))
            return;

        // reading ContentSlot builds a never-shown screen, without it every field below is null
        _ = ContentSlot;

        int index = -1;
        for (int i = 0; i < _hostGroups.Count; i++)
        {
            if (string.Equals(_hostGroups[i].Id, group.GroupId, StringComparison.Ordinal))
            {
                index = i;
                break;
            }
        }
        if (index < 0)
        {
            _hostGroups.Add(new HostGroupOption(group.GroupId, group.GroupTag, groupName, group.MembersOnly));
            index = _hostGroups.Count - 1;
        }

        _hostGroupIndex = index + 1;
        SelectGroupAccess(group.MembersOnly);
        _newWorldNameInput.Text.Value = worldName ?? string.Empty;

        var allowed = WorldTemplates.AllowedModes(_template);
        for (int i = 0; i < allowed.Count; i++)
        {
            if (allowed[i] == mode)
            {
                SelectMode(mode);
                break;
            }
        }

        ApplyHostForRow();
        OpenCreate();
        UpdateNewWorldNameLabel();
        MarkDirty();
    }

    // Groups page Live pill. one join path for cards, session strip rows and event rows
    public void JoinListedSession(SessionListEntry entry)
    {
        // build the screen first, the status line may belong to a never-shown screen
        _ = ContentSlot;
        JoinSession(entry);
    }

    private void HostWorld()
    {
        var manager = Manager;
        if (manager == null)
        {
            SetCreateStatus(WorldsLocale.NoManager.Resolve(), DashTheme.Warning);
            return;
        }

        var picked = SelectedHostGroup;
        string typed = _newWorldNameInput.Text.Value?.Trim() ?? string.Empty;
        var name = typed.Length > 0 ? typed : DefaultWorldName();
        var mode = WorldTemplates.DefaultMode(_template);
        foreach (var allowed in WorldTemplates.AllowedModes(_template))
        {
            if (allowed == _mode) { mode = _mode; break; }
        }

        var hosting = picked.HasValue
            ? new GroupHosting(picked.Value.Id, picked.Value.Tag, _groupMembersOnly)
            : null;

        SetCreateStatus(WorldsLocale.Hosting(name).Resolve(), DashTheme.TextDim);
        var world = manager.HostNewWorld(_template, name, _access, _maxUsers, mode, hosting, mature: _createMature.Value);
        if (world == null)
        {
            SetCreateStatus(WorldsLocale.HostFailed.Resolve(), DashTheme.Negative);
            return;
        }

        string hosted = WorldsLocale.Hosted(name, WorldsLocale.Mode(mode)).Resolve();
        SetCreateStatus(hosted, DashTheme.TextDim);
        // hosting focuses the new world and leaves the create page, so repeat the result on the main status line
        SetStatus(hosted, DashTheme.TextDim);
        _newWorldNameInput.Text.Value = string.Empty;
        SetFieldFocus(FieldFocus.None);
        UpdateNewWorldNameLabel();
        SelectFilter(hosting != null ? Filter.Group : Filter.Open);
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
        _gridPage = 0;
        SetFieldFocus(FieldFocus.None);
        _dataDirty = true;
    }

    private void UpdateQueryLabel()
    {
        if (_queryLabel == null || _queryLabel.IsDestroyed)
            return;
        _clearQuery?.SetActive(_page == Page.Grid && _query.Length > 0);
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

    private void UpdateNewWorldNameLabel()
    {
        if (_newWorldNameInput == null || _newWorldNameInput.IsDestroyed)
            return;
        string hint = NameHint(DefaultWorldName()).Resolve();
        if (!string.Equals(_newWorldNameInput.Placeholder.Value, hint, StringComparison.Ordinal))
            _newWorldNameInput.Placeholder.Value = hint;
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
            _gridPage = 0;
            UpdateQueryLabel();
            _dataDirty = true;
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
            _gridPage = 0;
            UpdateQueryLabel();
            _dataDirty = true;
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
            // Escape backs out of detail/create before it falls through to closing the dash
            if (_page != Page.Grid)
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

    private bool Matches(string title, string meta)
    {
        if (_query.Length == 0)
            return true;
        return title.Contains(_query, StringComparison.OrdinalIgnoreCase)
            || meta.Contains(_query, StringComparison.OrdinalIgnoreCase);
    }

    // SCROLLBAR

    private void OnHandlePress(UIInteractionContext context)
    {
        _scroll?.StopScrolling();
        _handlePressY = context.LocalPoint.y;
        _handlePressScroll = _scroll?.AbsolutePosition.y ?? 0f;
        _handleTarget = _handlePressScroll;
        _handleDragging = false;
    }

    private void OnHandleDrag(UIInteractionContext context)
    {
        if (_scroll == null)
            return;
        float viewportHeight = _viewportRect.ArrangedRect.height;
        float contentHeight = _contentRect.ArrangedRect.height;
        if (viewportHeight <= LaidOutViewportFloor || contentHeight <= 0f)
            return;
        float maxScroll = MathF.Max(0f, contentHeight - viewportHeight);
        if (maxScroll <= 0f)
            return;
        float handleHeight = MathF.Max(30f, viewportHeight * (viewportHeight / contentHeight));
        float travel = viewportHeight - handleHeight;
        if (travel <= 0f)
            return;
        // handle down, local Y decreasing, scrolls content down. AbsolutePosition goes through ScrollRect and fires
        // ScrollChanged -> UpdateScrollHandle
        // no explicit canvas dirty, that re-tessellates the whole bloody grid every drag frame
        float deltaY = context.LocalPoint.y - _handlePressY;
        float scrolled = _handlePressScroll - deltaY * (maxScroll / travel);
        _handleTarget = System.Math.Clamp(scrolled, 0f, maxScroll);
        _handleDragging = true;
        float shown = DashScrollbar.Follow(_scroll.AbsolutePosition.y, _handleTarget, World);
        _scroll.AbsolutePosition = new float2(0f, System.Math.Clamp(shown, 0f, maxScroll));
    }

    // on release the list stays where the last drag frame put it, not where the release jolted it
    private void OnHandleRelease(UIInteractionContext context)
    {
        if (!_handleDragging)
            return;
        _handleDragging = false;
        if (_scroll != null && !_scroll.IsDestroyed)
            _scroll.AbsolutePosition = new float2(0f, _handleTarget);
    }

    private void UpdateScrollHandle()
    {
        if (_scroll == null || _scrollTrack == null || _scrollHandle == null || IsDestroyed)
            return;
        float viewportHeight = _viewportRect.ArrangedRect.height;
        if (viewportHeight <= LaidOutViewportFloor)
        {
            // no real viewport rect yet, retry next frame, bounded
            if (_scrollHandleRetries++ < 30)
                World?.RunInUpdates(1, UpdateScrollHandle);
            return;
        }
        _scrollHandleRetries = 0;

        float contentHeight = _contentRect.ArrangedRect.height;
        if (contentHeight <= 0f)
            return;

        float maxScroll = MathF.Max(0f, contentHeight - viewportHeight);
        // gate ActiveSelf writes, Sync.Value isnt change-gated so a same-value write flags layout change every scroll
        // frame, ffs
        // grid arithmetic and real layout disagree by a few units so overhang under a Gap counts as fitting, no bar
        if (maxScroll <= DashTheme.Gap)
        {
            BrowserParts.SetActive(_scrollTrack, false);
            if (_scroll.NormalizedPosition.y != 0f)
                _scroll.NormalizedPosition = float2.Zero;
            return;
        }
        BrowserParts.SetActive(_scrollTrack, true);
        if (_scroll.AbsolutePosition.y > maxScroll)
            _scroll.AbsolutePosition = new float2(0f, maxScroll);
        float handleHeight = MathF.Max(30f, viewportHeight * (viewportHeight / contentHeight));
        float fraction = System.Math.Clamp(_scroll.AbsolutePosition.y / maxScroll, 0f, 1f);
        float offset = fraction * (viewportHeight - handleHeight);
        _scrollHandle.OffsetMax.Value = new float2(0f, -offset);
        _scrollHandle.OffsetMin.Value = new float2(0f, -(offset + handleHeight));
    }

    // STATUS

    // last action result like "Closed 'X'" or "Already joining..." or live join progress while loading. progress wins
    // over the message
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
        var loader = Lumora.Core.Engine.Current?.WorldLoadingService;
        if (loader != null && loader.IsLoading)
        {
            var operation = loader.CurrentOperation;
            BrowserParts.SetText(_statusLabel, JoinProgress(operation?.WorldName ?? string.Empty, operation?.StatusMessage ?? string.Empty,
                (int)((operation?.Progress ?? 0f) * 100f)).Resolve());
            BrowserParts.SetColor(_statusLabel.Color, DashTheme.Accent);
            BrowserParts.SetActive(_statusRow, true);
            return;
        }
        if (loader?.LastFailed is { } failed && !ReferenceEquals(failed, _failureShown))
        {
            _failureShown = failed;
            // only failures from the last 10 s, older ones are over
            if (DateTime.UtcNow - loader.LastFailedAt < TimeSpan.FromSeconds(10))
            {
                SetStatus(JoinFailedWord.WithArgs(failed.WorldName, failed.ErrorMessage ?? string.Empty).Resolve(), DashTheme.Warning);
                return;
            }
        }
        BrowserParts.SetText(_statusLabel, _message);
        BrowserParts.SetColor(_statusLabel.Color, _messageColor);
        BrowserParts.SetActive(_statusRow, _message.Length > 0);
    }

    private void SetCreateStatus(string text, in color textColor)
    {
        BrowserParts.SetText(_createStatus, text);
        BrowserParts.SetColor(_createStatus.Color, textColor);
        MarkDirty();
    }

    // HELPERS

    private static SessionBrowser? GetBrowser()
    {
        var root = Lumora.Core.Engine.Current?.WorldManager?.UserspaceWorld?.RootSlot;
        if (root == null)
            return null;
        var browser = root.GetComponent<SessionBrowser>() ?? root.AttachComponent<SessionBrowser>();
        browser.StartScanning();
        return browser;
    }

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

    private readonly struct CardData
    {
        public readonly string Key;
        public readonly string Name;
        public readonly string Meta;
        public readonly WorldMode? Mode;
        public readonly string? Badge;
        public readonly bool Highlighted;
        public readonly IAssetProvider<TextureAsset>? Art;
        // host-announced group tag or empty, never guessed. no grouptag: tag means no chip
        public readonly string GroupTag;
        // null when no friends are in it
        public readonly IReadOnlyList<FriendInfo>? Friends;
        public readonly bool Mature;

        public CardData(string key, string name, string meta, WorldMode? mode, string? badge,
            bool highlighted, IAssetProvider<TextureAsset>? art, string groupTag = "", IReadOnlyList<FriendInfo>? friends = null, bool mature = false)
        {
            Mature = mature;
            Key = key;
            Name = name;
            Meta = meta;
            Mode = mode;
            Badge = badge;
            Highlighted = highlighted;
            Art = art;
            GroupTag = groupTag ?? string.Empty;
            Friends = friends;
        }
    }
}
