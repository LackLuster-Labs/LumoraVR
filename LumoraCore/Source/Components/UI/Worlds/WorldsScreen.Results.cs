// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Core.Localization;
using Lumora.Core.WorldBrowsing;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// one grid page for search, a saved list, where you were, the worlds open here and your own published ones. search
// gets its sort and filters above the grid, a list its pills and its rename, history its clear
public sealed partial class WorldsScreen
{
    private const int ResultsPageSize = 24;
    private const float SearchPause = 0.35f;
    private const float HeadLabelHeight = 18f;

    private static readonly LocaleText SortLabel = "Worlds.Search.Sort".AsLocale("SORT");
    private static readonly LocaleText ShowLabel = "Worlds.Search.Show".AsLocale("ONLY SHOW");
    private static readonly LocaleText ModeLabel = "Worlds.Search.Mode".AsLocale("MODE");
    private static readonly LocaleText ForLabel = "Worlds.Search.For".AsLocale("WHAT IT'S FOR");
    private static readonly LocaleText LeaveOutLabel = "Worlds.Search.LeaveOut".AsLocale("LEAVE OUT");
    private static readonly LocaleText AnyWord = "Worlds.Search.Any".AsLocale("Any");
    private static readonly LocaleText Looking = "Worlds.Published.Loading".AsLocale("Looking…");
    private static readonly LocaleText SearchNothing = "Worlds.Search.Nothing".AsLocale("Nothing matches. Try fewer filters or other words.");
    private static readonly LocaleText SearchFrom = "Worlds.Search.Unreachable".AsLocale("The world list can't be reached right now, only sessions found here are shown.");
    private static readonly LocaleText SavedNone = "Worlds.Saved.None".AsLocale("No lists yet. Open a world and press Save to start one.");
    private static readonly LocaleText SavedEmpty = "Worlds.Saved.Empty".AsLocale("Nothing in this list yet.");
    private static readonly LocaleText SavedSignedOut = "Worlds.Saved.SignedOut".AsLocale("Sign in to keep lists of worlds.");
    private static readonly LocaleText SavedGone = "Worlds.Saved.Gone".AsLocale("{0, plural, one {# world in this list was taken down or made private.} other {# worlds in this list were taken down or made private.}}");
    private static readonly LocaleText RenameLabel = "Worlds.Saved.Rename".AsLocale("Rename");
    private static readonly LocaleText DeleteListLabel = "Worlds.Saved.Delete".AsLocale("Delete list");
    private static readonly LocaleText DeleteListTitle = "Worlds.Saved.Delete.Title".AsLocale("Delete this list?");
    private static readonly LocaleText RecentNone = "Worlds.Recent.None".AsLocale("Worlds you visit show up here, so you can find your way back.");
    private static readonly LocaleText RecentSignedOut = "Worlds.Recent.SignedOut".AsLocale("Sign in to keep a history of where you've been.");
    private static readonly LocaleText ClearHistoryLabel = "Worlds.Recent.Clear".AsLocale("Clear history");
    private static readonly LocaleText ClearHistoryTitle = "Worlds.Recent.Clear.Title".AsLocale("Clear where you've been?");
    private static readonly LocaleText ClearHistoryText = "Worlds.Recent.Clear.Message".AsLocale("Your list of recent worlds and sessions is emptied on every device.");
    private static readonly LocaleText OpenNone = "Worlds.Empty.Open".AsLocale("No worlds open. Host one with + New World.");
    private static readonly LocaleText MineEmpty = "Worlds.Mine.Empty".AsLocale("You haven't published anything yet. Open a saved world in your inventory and press Publish.");
    private static readonly LocaleText MineSignedOut = "Worlds.Mine.SignedOut".AsLocale("Sign in to see the worlds you have published.");
    private static readonly LocaleText ListedBadge = "Worlds.Published.Badge.Hidden".AsLocale("Hidden");

    private static LocaleText DeleteListText(string name) => "Worlds.Saved.Delete.Message".AsLocale("'{0}' goes away. The worlds in it stay as they are.", name);
    private static LocaleText PagerRange(int first, int last, long held) => "Worlds.Pager.Range".AsLocale("{0}-{1} of {2}", first, last, held);

    private static LocaleText SortWord(SearchSort sort) => sort switch
    {
        SearchSort.People => "Worlds.Sort.People".AsLocale("Most people now"),
        SearchSort.New => "Worlds.Sort.New".AsLocale("New"),
        SearchSort.Updated => "Worlds.Sort.Updated".AsLocale("Recently updated"),
        SearchSort.Random => "Worlds.Sort.Random".AsLocale("Surprise me"),
        _ => "Worlds.Sort.Popular".AsLocale("Popular lately"),
    };

    private static LocaleText ShowWord(SearchShow show) => show switch
    {
        SearchShow.Friends => "Worlds.Show.Friends".AsLocale("Friends there"),
        SearchShow.Space => "Worlds.Show.Space".AsLocale("Has room"),
        SearchShow.Standalone => "Worlds.Show.Standalone".AsLocale("Works on standalone"),
        SearchShow.Lan => "Worlds.Show.Lan".AsLocale("On this network"),
        SearchShow.Hosting => "Worlds.Show.Hosting".AsLocale("Hosted by me"),
        SearchShow.Groups => "Worlds.Show.Groups".AsLocale("My groups"),
        _ => "Worlds.Show.Featured".AsLocale("Featured"),
    };

    private Slot _resultsRoot = null!;
    private Slot _resultsContent = null!;
    private ScrollContentSizer _resultsSizer = null!;
    private DashScrollbar _resultsBar = null!;
    private ScrollRect _resultsScroll = null!;
    private Slot _searchHead = null!;
    private Slot _savedHead = null!;
    private Slot _recentHead = null!;
    private Slot _grid = null!;
    private Slot _resultsEmptySlot = null!;
    private Text _resultsEmpty = null!;
    private readonly Dictionary<string, WorldCard> _gridCards = new(StringComparer.Ordinal);
    private readonly List<string> _gridOrder = new();
    private float _resultsWidth;
    private int _resultsPage;

    private Slot _pagerRow = null!;
    private Text _pagerCount = null!;
    private Text _pagerPage = null!;
    private PillButton _pagerPrev = null!;
    private PillButton _pagerNext = null!;
    private long _resultsTotal;

    private SearchSort _searchSort = SearchSort.People;
    private readonly HashSet<SearchShow> _searchShow = new();
    private WorldMode? _searchMode;
    private string _searchCategory = string.Empty;
    private readonly HashSet<string> _searchHidden = new(StringComparer.Ordinal);
    private string _searchAsked = string.Empty;
    private string _searchWanted = string.Empty;
    private float _searchWait;
    private int _searchTicket;
    private bool _searchLoading;
    private WorldPage? _searchAnswer;
    private string? _searchSeed;
    private readonly List<(SearchSort Sort, PillButton Pill)> _sortPills = new();
    private readonly List<(SearchShow Show, PillButton Pill)> _showPills = new();
    private readonly List<(WorldMode Mode, PillButton Pill)> _searchModePills = new();
    private readonly List<(string Id, PillButton Pill)> _forPills = new();
    private readonly List<(string Id, PillButton Pill)> _leaveOutPills = new();

    private string _savedList = string.Empty;
    private string _savedAsked = string.Empty;
    private int _savedTicket;
    private WorldPage? _savedAnswer;
    private Slot _savedPills = null!;
    private string _savedPillsKey = string.Empty;
    private readonly List<(string Id, PillButton Pill)> _savedListPills = new();
    private TextInput _renameField = null!;

    private void BuildResultsPage(Slot pages)
    {
        _resultsRoot = BrowserParts.Child(pages, "Results");
        var body = ScrollBody(_resultsRoot);
        _resultsContent = body.Content;
        _resultsSizer = body.Sizer;
        _resultsBar = body.Bar;
        _resultsScroll = body.Scroll;

        BuildSearchHead(_resultsContent);
        BuildSavedHead(_resultsContent);
        BuildRecentHead(_resultsContent);

        _grid = _resultsContent.AddSlot("Grid");
        _grid.AttachComponent<RectTransform>();
        var wrap = _grid.AttachComponent<WrapLayout>();
        wrap.Spacing.Value = DashTheme.GapLarge;
        wrap.LineSpacing.Value = DashTheme.GapLarge;
        wrap.RowAlignment.Value = LayoutAlignment.Start;

        _resultsEmptySlot = _resultsContent.AddSlot("Empty");
        _resultsEmptySlot.AttachComponent<RectTransform>();
        BrowserParts.Height(_resultsEmptySlot, 40f);
        _resultsEmpty = _parts.Label(_resultsEmptySlot, string.Empty, DashTheme.FontBody, DashTheme.TextMuted, BrowserParts.Weight.Regular, wrap: true);
        _resultsEmptySlot.ActiveSelf.Value = false;

        _resultsRoot.ActiveSelf.Value = false;
    }

    private Slot HeadRow(Slot parent, string name, LocaleText label)
    {
        var labelSlot = parent.AddSlot(name + "Label");
        labelSlot.AttachComponent<RectTransform>();
        BrowserParts.Height(labelSlot, HeadLabelHeight);
        LocaleTextRegistry.Bind(_parts.Label(labelSlot, label.Resolve(), DashTheme.FontLabel, DashTheme.TextMuted, BrowserParts.Weight.Semibold), label);
        var row = parent.AddSlot(name);
        row.AttachComponent<RectTransform>();
        var wrap = row.AttachComponent<WrapLayout>();
        wrap.Spacing.Value = PillGap;
        wrap.LineSpacing.Value = PillGap;
        wrap.RowAlignment.Value = LayoutAlignment.Start;
        return row;
    }

    private static Slot HeadColumn(Slot parent, string name)
    {
        var head = parent.AddSlot(name);
        head.AttachComponent<RectTransform>();
        var column = head.AttachComponent<VerticalLayout>();
        column.Spacing.Value = PillGap;
        column.StretchWidth.Value = true;
        column.StretchHeight.Value = false;
        head.ActiveSelf.Value = false;
        return head;
    }

    private PillButton HeadPill(Slot row, string label, Action press, float height = 30f)
        => _parts.AddButton(row, label, SessionOptionsForm.PillWidth(label), height, DashTheme.Surface, DashTheme.SurfaceHover,
            DashTheme.SurfacePressed, DashTheme.TextDim, BrowserParts.Weight.Semibold, press);

    private void BuildSearchHead(Slot content)
    {
        _searchHead = HeadColumn(content, "SearchHead");
        var sort = HeadRow(_searchHead, "Sort", SortLabel);
        foreach (SearchSort value in Enum.GetValues<SearchSort>())
        {
            var captured = value;
            _sortPills.Add((value, HeadPill(sort, SortWord(value).Resolve(), () => PickSort(captured))));
        }
        var show = HeadRow(_searchHead, "Show", ShowLabel);
        foreach (SearchShow value in Enum.GetValues<SearchShow>())
        {
            var captured = value;
            _showPills.Add((value, HeadPill(show, ShowWord(value).Resolve(), () => ToggleShow(captured))));
        }
        foreach (WorldMode mode in Enum.GetValues<WorldMode>())
        {
            var captured = mode;
            _searchModePills.Add((mode, HeadPill(show, WorldsLocale.Mode(mode).Resolve(), () => ToggleMode(captured))));
        }
        var purpose = HeadRow(_searchHead, "For", ForLabel);
        _forPills.Add((string.Empty, HeadPill(purpose, AnyWord.Resolve(), () => PickFor(string.Empty))));
        foreach (var id in SessionCategories.All)
        {
            string captured = id;
            _forPills.Add((id, HeadPill(purpose, WorldBrowsingWords.Category(id), () => PickFor(captured))));
        }
        var leave = HeadRow(_searchHead, "LeaveOut", LeaveOutLabel);
        foreach (var id in WorldLabels.All)
        {
            string captured = id;
            _leaveOutPills.Add((id, HeadPill(leave, WorldBrowsingWords.Label(id), () => ToggleHidden(captured))));
        }
        PaintSearchHead();
    }

    private void BuildSavedHead(Slot content)
    {
        _savedHead = HeadColumn(content, "SavedHead");
        _savedPills = HeadRow(_savedHead, "Lists", SavedPlace);
        var edit = _savedHead.AddSlot("Edit");
        edit.AttachComponent<RectTransform>();
        BrowserParts.Height(edit, DashTheme.ControlHeight);
        var row = edit.AttachComponent<HorizontalLayout>();
        row.Spacing.Value = DashTheme.Gap;
        row.StretchWidth.Value = false;
        row.StretchHeight.Value = true;
        var field = edit.AddSlot("Name");
        field.AttachComponent<RectTransform>();
        field.AttachComponent<DrawBatchRoot>();
        var size = BrowserParts.Flex(field, 0f, 1f);
        size.MinWidth.Value = size.PreferredWidth.Value = 280f;
        _renameField = DashTextField.Attach(field, _parts.Regular, DashTheme.FontBody, string.Empty, 48);
        _renameField.EditingFinished += (_, _) => RenameList();
        var rename = Keyed(_parts.AddButton(edit, RenameLabel.Resolve(), 96f, DashTheme.ControlHeight, DashTheme.Surface, DashTheme.SurfaceHover,
            DashTheme.SurfacePressed, DashTheme.Text, BrowserParts.Weight.Semibold, RenameList), RenameLabel);
        ActionPaint.Soft(rename, ActionColour.Keep);
        var delete = Keyed(_parts.AddButton(edit, DeleteListLabel.Resolve(), 112f, DashTheme.ControlHeight, DashTheme.Surface, DashTheme.SurfaceHover,
            DashTheme.SurfacePressed, DashTheme.Text, BrowserParts.Weight.Semibold, DeleteList), DeleteListLabel);
        ActionPaint.Danger(delete);
    }

    private void BuildRecentHead(Slot content)
    {
        _recentHead = HeadColumn(content, "RecentHead");
        var row = _recentHead.AddSlot("Row");
        row.AttachComponent<RectTransform>();
        BrowserParts.Height(row, DashTheme.ControlHeight);
        var clear = Keyed(_parts.AddButton(row, ClearHistoryLabel.Resolve(), 132f, DashTheme.ControlHeight, DashTheme.Surface, DashTheme.SurfaceHover,
            DashTheme.SurfacePressed, DashTheme.Text, BrowserParts.Weight.Semibold, ClearHistory), ClearHistoryLabel);
        ActionPaint.Danger(clear);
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
        _pagerCount = _parts.Label(countSlot, string.Empty, DashTheme.FontSmall, DashTheme.TextMuted, BrowserParts.Weight.Regular);

        _pagerPrev = _parts.AddButton(_pagerRow, "‹", 34f, PagerHeight, DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.SurfacePressed,
            DashTheme.Text, BrowserParts.Weight.Semibold, () => TurnPage(-1));
        var pageSlot = _pagerRow.AddSlot("Page");
        pageSlot.AttachComponent<RectTransform>();
        BrowserParts.Size(pageSlot, 72f, PagerHeight);
        _pagerPage = _parts.Label(pageSlot, string.Empty, DashTheme.FontSmall, DashTheme.TextDim, BrowserParts.Weight.Regular, TextHorizontalAlignment.Center);
        _pagerNext = _parts.AddButton(_pagerRow, "›", 34f, PagerHeight, DashTheme.Surface, DashTheme.SurfaceHover, DashTheme.SurfacePressed,
            DashTheme.Text, BrowserParts.Weight.Semibold, () => TurnPage(1));
        _pagerRow.ActiveSelf.Value = false;
    }

    private int PageCount() => System.Math.Max(1, (int)((_resultsTotal + ResultsPageSize - 1) / ResultsPageSize));

    private void TurnPage(int step)
    {
        int page = System.Math.Clamp(_resultsPage + step, 0, PageCount() - 1);
        if (page == _resultsPage)
            return;
        _resultsPage = page;
        _resultsScroll.NormalizedPosition = Lumora.Core.Math.float2.Zero;
        _dataDirty = true;
        MarkDirty();
    }

    private void UpdatePager()
    {
        if (_pagerRow == null || _pagerRow.IsDestroyed)
            return;
        bool paged = _place is Place.Search or Place.Saved or Place.Mine;
        int pages = PageCount();
        bool show = _page == Page.Results && paged && pages > 1;
        BrowserParts.SetActive(_pagerRow, show);
        if (!show)
            return;
        int first = _resultsPage * ResultsPageSize + 1;
        long last = System.Math.Min(_resultsTotal, (long)(_resultsPage + 1) * ResultsPageSize);
        BrowserParts.SetText(_pagerCount, PagerRange(first, (int)last, _resultsTotal).Resolve());
        BrowserParts.SetText(_pagerPage, $"{_resultsPage + 1} / {pages}");
        _pagerPrev.SetEnabled(_resultsPage > 0);
        _pagerNext.SetEnabled(_resultsPage < pages - 1);
    }

    private void ApplyResultsHead()
    {
        bool results = _page == Page.Results;
        BrowserParts.SetActive(_searchHead, results && _place == Place.Search);
        BrowserParts.SetActive(_savedHead, results && _place == Place.Saved && WorldDirectory.Lists.Count > 0);
        BrowserParts.SetActive(_recentHead, results && _place == Place.Recent && WorldDirectory.Recents.Count > 0);
        _resultsSizer?.Invalidate();
    }

    private void FitResults()
    {
        float width = SettingsUI.Rect(_resultsContent).ArrangedRect.width;
        if (width > LaidOutViewportFloor && MathF.Abs(width - _resultsWidth) > 0.5f)
        {
            _resultsWidth = width;
            _resultsSizer.Invalidate();
        }
        _resultsBar.Refresh();
    }

    private void ResetSearch()
    {
        _searchShow.Clear();
        _searchMode = null;
        _searchCategory = string.Empty;
        _searchHidden.Clear();
        _searchSort = SearchSort.People;
        _searchSeed = null;
        PaintSearchHead();
    }

    private void PickSort(SearchSort sort)
    {
        _searchSort = sort;
        _searchSeed = null;
        SearchChanged();
    }

    private void ToggleShow(SearchShow show)
    {
        if (!_searchShow.Remove(show))
            _searchShow.Add(show);
        SearchChanged();
    }

    private void ToggleMode(WorldMode mode)
    {
        _searchMode = _searchMode == mode ? null : mode;
        SearchChanged();
    }

    private void PickFor(string id)
    {
        _searchCategory = id;
        SearchChanged();
    }

    private void ToggleHidden(string id)
    {
        if (!_searchHidden.Remove(id))
            _searchHidden.Add(id);
        SearchChanged();
    }

    private void SearchChanged()
    {
        _resultsPage = 0;
        PaintSearchHead();
        _dataDirty = true;
    }

    private void PaintSearchHead()
    {
        foreach (var (sort, pill) in _sortPills)
            ActionPaint.Pick(pill, sort == _searchSort);
        foreach (var (show, pill) in _showPills)
            ActionPaint.Pick(pill, _searchShow.Contains(show));
        foreach (var (mode, pill) in _searchModePills)
            ActionPaint.Pick(pill, _searchMode == mode);
        foreach (var (id, pill) in _forPills)
            ActionPaint.Pick(pill, id == _searchCategory);
        foreach (var (id, pill) in _leaveOutPills)
            ActionPaint.Pick(pill, _searchHidden.Contains(id));
        MarkDirty();
    }

    private string SearchSignature()
        => string.Join("|", _query, _searchSort, string.Join(",", _searchShow), _searchMode?.ToString() ?? string.Empty, _searchCategory,
            string.Join(",", _searchHidden), _resultsPage, AccountEmail.AgeFlag);

    // the published half waits for a pause in typing, the live half answers at once
    private void TickSearch(float delta)
    {
        if (_page != Page.Results || _place != Place.Search)
            return;
        string wanted = SearchSignature();
        if (wanted != _searchWanted)
        {
            bool typing = _searchWanted.Length > 0 && wanted.Split('|')[0] != _searchWanted.Split('|')[0];
            _searchWanted = wanted;
            _searchWait = typing ? SearchPause : 0f;
        }
        if (_searchWanted == _searchAsked)
            return;
        _searchWait -= delta;
        if (_searchWait > 0f)
            return;
        _searchAsked = _searchWanted;
        if (WorldSearch.LiveOnly(_searchShow, _searchMode) && !_searchShow.Contains(SearchShow.Friends) && !_searchShow.Contains(SearchShow.Space))
        {
            // a filter no world record can answer, the live half is the whole answer
            _searchAnswer = new WorldPage();
            _searchLoading = false;
            _dataDirty = true;
            return;
        }
        var tag = WorldSearch.WorldTagFor(_searchCategory);
        var query = new WorldQuery
        {
            Text = _query.Length > 0 ? _query : null,
            Sort = WorldSearch.ServiceSort(_searchSort),
            Categories = tag != null ? new[] { tag } : null,
            HideLabels = _searchHidden.Count > 0 ? new List<string>(_searchHidden) : null,
            StandaloneOnly = _searchShow.Contains(SearchShow.Standalone),
            WithFriends = _searchShow.Contains(SearchShow.Friends),
            WithSpace = _searchShow.Contains(SearchShow.Space),
            Featured = _searchShow.Contains(SearchShow.Featured) ? true : null,
            Seed = _searchSort == SearchSort.Random ? _searchSeed : null,
            Page = _resultsPage + 1,
            PageSize = ResultsPageSize,
        };
        int ticket = ++_searchTicket;
        _searchLoading = true;
        StartTask(async () =>
        {
            var page = await WorldDirectory.SearchAsync(query);
            await WorldContext.ToWorld();
            if (IsDestroyed || ticket != _searchTicket)
                return;
            _searchLoading = false;
            _searchAnswer = page;
            if (page.Seed != null)
                _searchSeed = page.Seed;
            _dataDirty = true;
        });
    }

    private void SyncResults()
    {
        var cards = new List<WorldCardData>();
        string empty = string.Empty;
        _resultsTotal = 0;
        switch (_place)
        {
            case Place.Search:
                empty = SearchCards(cards);
                break;
            case Place.Saved:
                empty = SavedCards(cards);
                break;
            case Place.Recent:
                if (!WorldDirectory.SignedIn)
                    empty = RecentSignedOut.Resolve();
                foreach (var visit in WorldDirectory.Recents)
                    cards.Add(RecentCard(visit));
                if (cards.Count == 0 && empty.Length == 0)
                    empty = RecentNone.Resolve();
                break;
            case Place.Open:
                foreach (var world in _openWorlds)
                    cards.Add(OpenCard(world));
                if (cards.Count == 0)
                    empty = OpenNone.Resolve();
                break;
            case Place.Mine:
                empty = MineCards(cards);
                break;
        }
        ApplyResultsHead();
        SyncGrid(cards);
        bool none = cards.Count == 0;
        BrowserParts.SetActive(_grid, !none);
        if (_resultsEmptySlot.ActiveSelf.Value != (none || empty.Length > 0))
        {
            _resultsEmptySlot.ActiveSelf.Value = none || empty.Length > 0;
            _structural = true;
        }
        BrowserParts.SetText(_resultsEmpty, empty);
        UpdatePager();
    }

    private string SearchCards(List<WorldCardData> cards)
    {
        var filter = new SessionFilter
        {
            Text = _query.Length > 0 ? _query : null,
            Category = _searchCategory.Length > 0 ? _searchCategory : null,
            HasSpace = _searchShow.Contains(SearchShow.Space),
            WithFriends = _searchShow.Contains(SearchShow.Friends),
            // the worlds you're in and the ones you host are results too, Hosted by me needs them
            IncludeOpenHere = true,
            Sort = SessionSort.Busiest,
        };
        var sessions = new List<LiveSession>();
        foreach (var session in WorldDirectory.Sessions(filter))
        {
            if (WorldSearch.Passes(session, _searchShow, _searchMode, _myGroupIds))
                sessions.Add(session);
        }
        var published = _searchAnswer?.Items ?? (IReadOnlyList<PublishedWorldInfo>)Array.Empty<PublishedWorldInfo>();
        bool liveOnly = WorldSearch.LiveOnly(_searchShow, _searchMode);
        bool recordOnly = WorldSearch.RecordOnly(_searchShow, _searchHidden);
        var merged = WorldSearch.Merge(sessions, published, _searchSort, liveOnly, recordOnly, _resultsPage == 0);
        foreach (var result in merged)
            cards.Add(ResultCard(result));
        _resultsTotal = System.Math.Max(_searchAnswer?.Total ?? 0, cards.Count);
        if (cards.Count > 0)
            return _searchAnswer is { Ok: false } ? SearchFrom.Resolve() : string.Empty;
        if (_searchLoading)
            return Looking.Resolve();
        return SearchNothing.Resolve();
    }

    private WorldCardData ResultCard(SearchResult result)
    {
        if (result.World != null)
            return PublishedCard(result.World);
        // a world only known from its sessions, the busiest one speaks for it
        LiveSession? lead = null;
        foreach (var session in result.Sessions)
        {
            if (lead == null || session.People > lead.People)
                lead = session;
        }
        var card = LiveCard(lead!);
        card.Key = result.Key;
        int people = 0, capacity = 0;
        var friends = new List<FriendInfo>();
        foreach (var session in result.Sessions)
        {
            people += session.People;
            capacity += session.Capacity;
            friends.AddRange(session.Friends);
        }
        card.People = people;
        card.Capacity = capacity;
        card.Friends = friends.Count > 0 ? friends : null;
        card.Badge = result.Sessions.Count > 1 ? SessionsWord(result.Sessions.Count).Resolve() : card.Badge;
        return card;
    }

    private static LocaleText SessionsWord(int count) => "Worlds.Card.Sessions".AsLocale("{0, plural, one {# session} other {# sessions}}", count);

    private WorldCardData OpenCard(World world)
    {
        string key = KeyForWorld(world);
        bool focused = ReferenceEquals(world, Manager?.FocusedWorld);
        return new WorldCardData
        {
            Key = key,
            Name = WorldDisplayName(world),
            Meta = OpenMeta(world, focused),
            Mode = world.Mode,
            Highlighted = focused,
            Art = OfferThumbnail(key, world.PreviewThumbnailBase64),
            GroupTag = GroupSessionTags.WorldShortTag(world),
            Mature = IsMature(world),
            Close = CloseActionFor(world),
        };
    }

    private string MineCards(List<WorldCardData> cards)
    {
        _feed.Want(PublishedFeed.Kind.Mine, _query, Array.Empty<string>(), _resultsPage, ResultsPageSize, false);
        foreach (var world in _feed.Items)
        {
            if (_query.Length > 0 && !world.Name.Contains(_query, StringComparison.OrdinalIgnoreCase)
                && !world.Description.Contains(_query, StringComparison.OrdinalIgnoreCase))
                continue;
            var card = PublishedCard(world);
            card.Badge = world.Moderation is "Hidden" or "TakenDown" ? ListedBadge.Resolve()
                : world.Visibility switch
                {
                    WorldVisibility.Listed => PublishPage.Listed.Resolve(),
                    WorldVisibility.Unlisted => PublishPage.Unlisted.Resolve(),
                    _ => PublishPage.Private.Resolve(),
                };
            cards.Add(card);
        }
        _resultsTotal = _feed.Total;
        if (cards.Count > 0)
            return string.Empty;
        if (Lumora.Core.Engine.Current?.CDNClient?.IsAuthenticated != true)
            return MineSignedOut.Resolve();
        if (_feed.Problem != null)
            return _feed.Problem;
        if (!_feed.Answered || _feed.Loading)
            return Looking.Resolve();
        return MineEmpty.Resolve();
    }

    private string SavedCards(List<WorldCardData> cards)
    {
        if (!WorldDirectory.SignedIn)
            return SavedSignedOut.Resolve();
        var lists = WorldDirectory.Lists;
        if (lists.Count == 0)
            return SavedNone.Resolve();
        SavedWorldList? picked = null;
        foreach (var list in lists)
        {
            if (list.Id == _savedList)
                picked = list;
        }
        if (picked == null)
        {
            picked = lists[0];
            _savedList = picked.Id;
        }
        SyncSavedPills(lists);

        string wanted = string.Join("|", picked.Id, picked.Count, picked.UpdatedAt.Ticks, _resultsPage);
        if (wanted != _savedAsked)
        {
            _savedAsked = wanted;
            if (!_renameField.IsFocused)
                _renameField.Text.Value = picked.Name;
            int ticket = ++_savedTicket;
            string listId = picked.Id;
            int page = _resultsPage + 1;
            StartTask(async () =>
            {
                var answer = await WorldDirectory.ListWorldsAsync(listId, page, ResultsPageSize);
                await WorldContext.ToWorld();
                if (IsDestroyed || ticket != _savedTicket)
                    return;
                _savedAnswer = answer;
                _dataDirty = true;
            });
        }
        _resultsTotal = picked.Count;
        if (_savedAnswer != null)
        {
            foreach (var world in _savedAnswer.Items)
                cards.Add(PublishedCard(world));
        }
        if (_savedAnswer is { Unavailable.Count: > 0 } gone)
            return SavedGone.WithArgs(gone.Unavailable.Count).Resolve();
        return cards.Count == 0 ? (_savedAnswer == null ? Looking : SavedEmpty).Resolve() : string.Empty;
    }

    private void SyncSavedPills(IReadOnlyList<SavedWorldList> lists)
    {
        var key = new System.Text.StringBuilder().Append(_savedList).Append('|');
        foreach (var list in lists)
            key.Append(list.Id).Append(':').Append(list.Name).Append(':').Append(list.Count).Append(';');
        if (key.ToString() == _savedPillsKey)
            return;
        _savedPillsKey = key.ToString();
        foreach (var (_, pill) in _savedListPills)
            pill.Root.Destroy();
        _savedListPills.Clear();
        foreach (var list in lists)
        {
            string id = list.Id;
            string word = BrowserParts.Truncate(list.Name, 28) + "  " + list.Count;
            var pill = HeadPill(_savedPills, word, () =>
            {
                _savedList = id;
                _resultsPage = 0;
                _savedAnswer = null;
                _dataDirty = true;
            });
            ActionPaint.Pick(pill, id == _savedList);
            _savedListPills.Add((id, pill));
        }
        _resultsSizer.Invalidate();
        _structural = true;
    }

    private void RenameList()
    {
        string name = _renameField.Text.Value?.Trim() ?? string.Empty;
        string listId = _savedList;
        if (name.Length == 0 || listId.Length == 0)
            return;
        StartTask(async () =>
        {
            var answer = await WorldDirectory.RenameListAsync(listId, name);
            await WorldContext.ToWorld();
            if (!answer.Ok)
                SetStatus(SaveToListPanel.ProblemWords(answer.Error), DashTheme.Warning);
            _savedPillsKey = string.Empty;
            _dataDirty = true;
        });
    }

    private void DeleteList()
    {
        string listId = _savedList;
        string name = string.Empty;
        foreach (var list in WorldDirectory.Lists)
        {
            if (list.Id == listId)
                name = list.Name;
        }
        if (listId.Length == 0)
            return;
        ModalHost.Confirm(Slot, DeleteListTitle, DeleteListText(name), DeleteListLabel, () =>
        {
            StartTask(async () =>
            {
                var answer = await WorldDirectory.DeleteListAsync(listId);
                await WorldContext.ToWorld();
                if (!answer.Ok)
                    SetStatus(SaveToListPanel.ProblemWords(answer.Error), DashTheme.Warning);
                _savedList = string.Empty;
                _savedAnswer = null;
                _savedPillsKey = string.Empty;
                _dataDirty = true;
            });
        });
    }

    private void ClearHistory()
    {
        ModalHost.Confirm(Slot, ClearHistoryTitle, ClearHistoryText, ClearHistoryLabel, () =>
        {
            StartTask(async () =>
            {
                await WorldDirectory.ClearRecentsAsync();
                await WorldContext.ToWorld();
                _dataDirty = true;
            });
        });
    }

    private void SyncGrid(List<WorldCardData> cards)
    {
        var keep = new HashSet<string>(StringComparer.Ordinal);
        foreach (var card in cards)
            keep.Add(card.Key);
        var dead = new List<string>();
        foreach (var pair in _gridCards)
        {
            if (!keep.Contains(pair.Key))
                dead.Add(pair.Key);
        }
        foreach (var key in dead)
        {
            _gridCards[key].Destroy();
            _gridCards.Remove(key);
            _structural = true;
        }
        bool moved = _gridOrder.Count != cards.Count;
        for (int i = 0; i < cards.Count; i++)
        {
            var data = cards[i];
            if (!_gridCards.TryGetValue(data.Key, out var card))
            {
                card = new WorldCard(_parts, _grid, "Card");
                string captured = data.Key;
                card.Activate = () => OpenKey(captured);
                _gridCards[data.Key] = card;
                _structural = true;
            }
            card.Apply(data, _parts, _faces, _facesLanded);
            if (!moved && !string.Equals(_gridOrder[i], data.Key, StringComparison.Ordinal))
                moved = true;
        }
        if (moved)
        {
            _gridOrder.Clear();
            for (int i = 0; i < cards.Count; i++)
            {
                _gridOrder.Add(cards[i].Key);
                var card = _gridCards[cards[i].Key];
                if (card.Root.SiblingIndex != i)
                    card.Root.InsertAtIndex(i);
            }
            _structural = true;
        }
        if (_structural)
            _resultsSizer.Invalidate();
    }
}
