// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Assets;
using Lumora.Core.Components.Import;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

[ComponentCategory("Hidden")]
public sealed partial class InventoryScreen : WidgetScreen, IDashboardKeyInput
{
    private const float BarHeight = 32f;
    private const float BarGap = DashTheme.Gap;
    private const float HereMinWidth = 80f;
    // as many MinCardWidth columns as fit, up to six, so a narrow window gets fewer wider cards, not six slivers
    private const int MaxColumns = 6;
    private const float MinCardWidth = 118f;
    private const int PageSize = 36;   // six full rows at six across
    private const float CardSpacing = 10f;
    private const float ContentPad = 4f;
    private const int BufferRows = 1;
    private const float LaidOutFloor = 20f;
    private const float DoublePressSeconds = 0.45f;
    private const float ConfirmSeconds = 3f;
    private const int SyncChars = 46;

    private enum Sort { AToZ, ZToA, Newest, Oldest, ByType }
    private enum Show { All = 0, Worlds = 1, Items = 2, Avatars = 3 }
    private enum Field { None, Search, Dialog }

    private const int SearchMax = 48;
    private Slot? _searchCell;
    private enum DialogKind { None, NewFolder, Rename, AddLink }

    private IInventorySource _source = new CloudInventorySource();

    private BrowserParts _parts = null!;
    private ThumbnailCache _thumbnails = null!;
    private InventoryFavourites? _favourites;
    private InventorySidebar _sidebar = null!;
    private Slot? _bar;
    private RectTransform? _barNav;
    private RectTransform? _barTools;
    private Slot? _pages;
    private Text? _status;
    private long _listedRevision = -1;
    private RectTransform? _viewportRect;
    private RectTransform? _contentRect;
    private Slot? _contentSlot;
    private ScrollRect? _scroll;
    private DashScrollbar? _scrollbar;
    private InventoryMoveCatcher? _catcher;
    private InventoryGhost? _ghost;
    private Slot? _dialogRoot;
    private Text? _dialogTitle;
    private Text? _dialogText;
    private Text? _dialogError;
    private readonly List<InventoryCard> _pool = new();
    private readonly List<(RectTransform rect, InventoryPlace place)> _dropRects = new();
    private int _boundFirstRow = -1;
    private float _lastCardW = -1f;
    private int _columns = MaxColumns;

    private int Columns => _columns;

    private int _page;
    private Sort _sort = Sort.AToZ;
    private Show _show = Show.All;
    private string _search = string.Empty;
    private Field _focus = Field.None;
    private readonly List<InventoryEntry> _entries = new();
    private readonly List<InventoryEntry> _visible = new();
    private int _loadSerial;
    private bool _loading;
    private bool _busy;

    private string? _selectedId;
    private DateTime _lastPress;
    private string? _lastPressId;

    private bool _pickForMove;
    private InventoryEntry? _carried;
    private string? _dropTarget;
    private float _confirmDeleteLeft;
    // folder move refused over a name clash, the bar offers a merge
    private (InventoryEntry Folder, InventoryPlace Target)? _mergeOffer;

    private DialogKind _dialog = DialogKind.None;
    private string _dialogBuffer = string.Empty;
    private string? _dialogProblem;

    private string? _notice;
    private color _noticeColor = DashTheme.TextDim;
    private bool _artDirty;
    // pictures keep decoding a few frames after the provider exists so cards keep checking till it shows, up to this long
    private const float ArtPatience = 10f;
    private float _artWaitLeft;
    private readonly HashSet<string> _thumbnailsAsked = new(StringComparer.Ordinal);

    // LIFECYCLE

    protected internal override bool ToEdges => true;

    protected override void OnShow()
    {
        base.OnShow();
        // another computer may have picked one since
        _sort = SavedSort();
        RefreshGroups();
        Reload();
        RecheckEmail();
        ShareInbox.Refresh();
    }

    public override void OnDestroy()
    {
        InventorySync.Changed -= OnSyncChanged;
        AccountEmail.Changed -= OnEmailChanged;
        Inventory.OpenRequested -= OnOpenRequested;
        ShareInbox.Changed -= OnInboxChanged;
        ShareInbox.OpenRequested -= OnIncomingRequested;
        _favourites?.Dispose();
        _thumbnails?.Clear();
        base.OnDestroy();
    }

    protected override void BuildContent(UIBuilder builder)
    {
        ResolveDashboard();
        _sort = SavedSort();
        _parts = new BrowserParts
        {
            Regular = _dashboard?.Font.Target,
            Semibold = _dashboard?.FontSemibold.Target ?? _dashboard?.Font.Target,
            Bold = _dashboard?.FontBold.Target ?? _dashboard?.Font.Target,
        };

        var root = builder.Current;
        var thumbHost = Slot.AddSlot("Thumbnails");
        _thumbnails = new ThumbnailCache(this, thumbHost);

        _sidebar = MakeSidebar(root);
        RebuildRoots();
        _bar = SettingsUI.Child(root, "Bar", new float2(0f, 1f), float2.One, float2.Zero, float2.Zero);
        BuildVerifyRow(root);
        BuildViewport(root);
        _pages = SettingsUI.Child(root, "Pages", float2.Zero, new float2(1f, 0f), float2.Zero, float2.Zero);
        var pageRow = _pages.AttachComponent<HorizontalLayout>();
        pageRow.Spacing.Value = 8f;
        pageRow.StretchWidth.Value = false;
        pageRow.StretchHeight.Value = true;
        pageRow.MainAlignment.Value = MainAxisAlignment.Center;

        // built last, above everything in the hit scan and draw order
        var catcherSlot = root.AddSlot("MoveCatcher");
        BrowserParts.Fill(catcherSlot.AttachComponent<RectTransform>());
        catcherSlot.AttachComponent<SkipLayout>();
        _catcher = catcherSlot.AttachComponent<InventoryMoveCatcher>();
        _catcher.Moved = OnCarryMoved;
        _catcher.Dropped = OnCarryDropped;
        catcherSlot.ActiveSelf.Value = false;

        var ghostHost = root.AddSlot("GhostHost");
        var ghostRect = ghostHost.AttachComponent<RectTransform>();
        BrowserParts.Fill(ghostRect);
        ghostHost.AttachComponent<SkipLayout>();
        _ghost = new InventoryGhost(_parts, ghostHost, ghostRect);

        BuildDialog(root);
        BuildShareDialog(root);
        BuildRequestsPanel(root);
        BuildIncomingPanel(root);
        InventorySync.Changed += OnSyncChanged;
        Inventory.OpenRequested += OnOpenRequested;
        ShareInbox.OpenRequested += OnIncomingRequested;
        _sidebar.SetIncoming(ShareInbox.Count);
        _favourites = new InventoryFavourites(OnUi, () => { RepaintCards(); RebuildBar(); });
        RebuildBar();
        RefreshGroups();
        Reload();
    }

    private InventorySidebar MakeSidebar(Slot root)
    {
        var sidebar = new InventorySidebar(_parts, root, () => OpenDialog(DialogKind.NewFolder), () => OpenDialog(DialogKind.AddLink));
        sidebar.StepPicked += NavigateBackTo;
        sidebar.RootPicked += OpenRoot;
        sidebar.RequestsPicked += OpenRequests;
        sidebar.IncomingPicked += OpenIncoming;
        sidebar.FilterPicked += id => { _show = (Show)id; _sidebar.SelectFilter(id); _page = 0; ApplyView(); };
        sidebar.AddFilter((int)Show.All, InventoryScreenLocale.ShowAll, "workspace");
        sidebar.AddFilter((int)Show.Worlds, InventoryScreenLocale.ShowWorlds, "worlds");
        sidebar.AddFilter((int)Show.Items, InventoryScreenLocale.ShowItems, "package");
        sidebar.AddFilter((int)Show.Avatars, InventoryScreenLocale.ShowAvatars, "avatar");
        sidebar.SelectFilter((int)_show);
        return sidebar;
    }

    private void BuildViewport(Slot root)
    {
        var host = SettingsUI.Fill(root, "Grid");
        _gridHost = host;
        var viewport = host.AddSlot("Viewport");
        _viewportRect = viewport.AttachComponent<RectTransform>();
        _viewportRect.AnchorMin.Value = float2.Zero;
        _viewportRect.AnchorMax.Value = float2.One;
        // the cards stand this far inside the view, so they line up with the title and the search
        _viewportRect.OffsetMin.Value = new float2(-ContentPad, 0f);
        _viewportRect.OffsetMax.Value = new float2(ContentPad, 0f);
        viewport.AttachComponent<Mask>();
        _scroll = viewport.AttachComponent<ScrollRect>();
        _scroll.ScrollSensitivity.Value = new float2(1f, 1f);
        // cards act on a press but a grid drag starts on one, so act on release
        _scroll.RowsActOnRelease.Value = true;
        _scroll.ScrollChanged += (_, _) => { _scrollbar?.Refresh(); RelayoutVirtual(force: false); };

        // empty grid drops the selection, which brings the bars save buttons back. Button before Image, an image
        // first
        // has its tint nicked as a hover ramp, cheers
        var backdrop = viewport.AddSlot("Backdrop");
        BrowserParts.Fill(backdrop.AttachComponent<RectTransform>());
        backdrop.AttachComponent<Button>().Clicked += (_, _) => ClearSelection();
        backdrop.AttachComponent<Image>().Tint.Value = new color(0f, 0f, 0f, 0f);

        _contentSlot = viewport.AddSlot("Content");
        _contentRect = _contentSlot.AttachComponent<RectTransform>();
        _contentRect.AnchorMin.Value = new float2(0f, 1f);
        _contentRect.AnchorMax.Value = new float2(1f, 1f);
        _contentRect.OffsetMin.Value = new float2(0f, -InventoryCard.Height);
        _contentRect.OffsetMax.Value = float2.Zero;
        _scroll.Content.Target = _contentRect;

        _scrollbar = BigPane.SlimBar(host);
        _scrollbar.Bind(_scroll, _viewportRect, _contentRect, MarkDirty);
    }

    // cloud results land on a task thread, anything touching the tree runs through here
    private void OnUi(Action action)
    {
        var world = World;
        if (world == null || IsDestroyed)
            return;
        world.RunSynchronously(() =>
        {
            if (!IsDestroyed)
                action();
        });
    }

    private void Await<T>(Task<T> task, Action<T> then, Action<string>? failed = null)
    {
        _ = task.ContinueWith(t =>
        {
            if (t.Status == TaskStatus.RanToCompletion)
                OnUi(() => then(t.Result));
            else
                OnUi(() =>
                {
                    _busy = false;
                    _loading = false;
                    string why = t.Exception?.GetBaseException().Message ?? InventoryScreenLocale.Failed.Resolve();
                    SetStatus(why, DashTheme.Warning);
                    failed?.Invoke(why);
                });
        });
    }

    // THE BAR

    public override void SwapLines(Dictionary<string, string> keys)
    {
        if (_bar == null || _bar.IsDestroyed)
            return;
        RebuildRoots();
        _boundFirstRow = -1;
        RelayoutVirtual(force: true);
        RebuildVerifyRow();
        if (_incomingOpen)
            RebuildIncoming();
        if (_requestsOpen)
            RebuildRequests();
        if (_shareOpen)
            RebuildShare();
    }

    private void FillTools(Slot tools)
    {
        bool canChange = CanEditHere;
        if (!_source.SignedIn)
            return;

        if (_carried.HasValue)
        {
            AddBarButton(tools, InventoryScreenLocale.Cancel, TabFill, CancelCarry);
            return;
        }

        if (_mergeOffer.HasValue)
        {
            AddMergeOffer(tools);
            return;
        }

        // right group follows the selection, nothing selected = the two world save buttons, else actions for the selection
        var selected = SelectedEntry();
        if (selected.HasValue)
        {
            var entry = selected.Value;
            AddEntryActions(tools, entry, canChange);
            _favourites?.AddButtons(tools, entry, AddStarButton, (text, tint) => SetStatus(text, tint));
        }
        else if (_search.Length == 0)
        {
            AddBarButton(tools, canChange ? InventoryScreenLocale.SaveHeld : InventoryScreenLocale.SaveHeldToMine, TabFill, SaveHeld);
            AddBarButton(tools, canChange ? InventoryScreenLocale.SaveAvatar : InventoryScreenLocale.SaveAvatarToMine, TabFill, SaveAvatar);
            // the library is no root of the side tree, so its delete requests are reached from in here
            if (Here.IsLibrary && RankIn(Inventory.LibraryId) <= 2 && _requestCounts.TryGetValue(Inventory.LibraryId, out int asked) && asked > 0)
                AddBarButton(tools, "trash", InventoryLibraryLocale.Requests(asked).Resolve(), TabFill, () => OpenRequests(Inventory.LibraryId, LibraryName));
        }

        AddBarButton(tools, SortLabel(_sort), TabFill, CycleSort);
        if (canChange)
            AddBarButton(tools, _pickForMove ? InventoryScreenLocale.Pick : InventoryScreenLocale.Move, _pickForMove ? AccentColor : TabFill, StartMove);
    }

    // change where allowed, share where allowed, remove a shared thing from this inventory, and open/spawn/wear/orb anywhere
    private void AddEntryActions(Slot tools, in InventoryEntry selected, bool canChange)
    {
        var entry = selected;
        bool reachable = entry.LinkAccess != InventoryAccess.None;
        if (entry.IsLibrary)
        {
            AddBarButton(tools, InventoryScreenLocale.Open, AccentColor, () => NavigateInto(entry));
            return;
        }
        if (entry.IsLink)
        {
            // anything shared in can be taken out, that is this account's no to it and nobody else's
            AddBarButton(tools, _confirmDeleteLeft > 0f ? InventoryScreenLocale.Confirm : InventoryScreenLocale.Remove,
                _confirmDeleteLeft > 0f ? DashTheme.Negative : TabFill, DeleteSelected);
            if (entry.IsKeptLink)
                AddBarButton(tools, InventoryScreenLocale.Rename, TabFill, () => OpenDialog(DialogKind.Rename));
            if (reachable)
                AddBarButton(tools, InventoryScreenLocale.CopyLink, TabFill, () => CopyLink(entry));
        }
        else
        {
            if (canChange)
                AddBarButton(tools, InventoryScreenLocale.Rename, TabFill, () => OpenDialog(DialogKind.Rename));
            AddDeleteAction(tools, entry);
            if (_canShare)
            {
                AddBarButton(tools, entry.IsShared ? InventoryScreenLocale.Sharing : InventoryScreenLocale.Share, entry.IsShared ? ShareFill : TabFill, () => OpenShare(entry));
                if (entry.IsShared)
                    AddBarButton(tools, InventoryScreenLocale.SpawnLink, TabFill, () => SpawnLinkCard(entry));
            }
        }
        if (!reachable)
            return;
        // the group's own say, its file never came with the row
        if (entry.Locked && entry.Kind != InventoryEntryKind.Folder)
        {
            AddBarButton(tools, InventoryScreenLocale.RoleLocked, ControlFill, () => RefuseLocked(entry));
            return;
        }
        switch (entry.Kind)
        {
            case InventoryEntryKind.Folder:
                AddBarButton(tools, InventoryScreenLocale.Open, AccentColor, () => NavigateInto(entry));
                break;
            case InventoryEntryKind.Item:
                if (entry.IsAvatar)
                    AddBarButton(tools, InventoryScreenLocale.Equip, TabFill, () => EquipItem(entry));
                AddBarButton(tools, InventoryScreenLocale.Spawn, AccentColor, () => SpawnItem(entry));
                break;
            case InventoryEntryKind.World:
                if (!entry.IsLink && _access.CanChange())
                    AddBarButton(tools, WorldsPublishLabel, TabFill, () => PublishWorld(entry));
                if (Lumora.Core.ServerWorldUrl.For(entry) is { } url)
                    AddBarButton(tools, Lumora.Core.ServerWorldUrl.Label, TabFill, () => CopyWorldUrl(url));
                AddBarButton(tools, InventoryScreenLocale.Orb, TabFill, () => SpawnWorldOrb(entry));
                AddBarButton(tools, InventoryScreenLocale.Open, AccentColor, () => OpenWorld(entry));
                break;
        }
    }

    private void AddDeleteAction(Slot tools, InventoryEntry entry)
    {
        bool confirming = _confirmDeleteLeft > 0f;
        if (AsksToDelete(entry))
        {
            if (entry.DeleteRequest is { } asked)
            {
                bool mine = asked.ByName == _myName;
                AddBarButton(tools, mine ? InventoryScreenLocale.TakeBackRequest : InventoryScreenLocale.DeleteAsked, mine ? TabFill : ControlFill,
                    mine ? () => WithdrawRequest(entry, asked) : (Action)(() => SetStatus(InventoryScreenLocale.DeleteAskedBy(asked.ByName).Resolve(), DashTheme.TextDim)));
                return;
            }
            AddBarButton(tools, confirming ? InventoryScreenLocale.Confirm : InventoryScreenLocale.AskToDelete, confirming ? DashTheme.Warning : TabFill,
                DeleteSelected);
            return;
        }
        if (!_access.CanChange())
            return;
        AddBarButton(tools, confirming ? InventoryScreenLocale.Confirm : InventoryScreenLocale.Delete, confirming ? DashTheme.Negative : TabFill, DeleteSelected);
    }

    // saves in the group but may not delete there straight away, so asks. the listing says which, a service that does
    // not say goes by the default rung, builders
    private bool AsksToDelete(in InventoryEntry entry)
        => !entry.IsLink && Here.IsGroup && entry.OwnerId != null && entry.OwnerId == Here.OwnerId
            && (_canDelete is bool deletes ? !deletes && _access.CanChange() : RankIn(entry.OwnerId) == 3);

    // true when the row is one this account's group role may not open or spawn, after saying so
    private bool RefuseLocked(in InventoryEntry entry)
    {
        if (!entry.Locked)
            return false;
        SetStatus((entry.Kind == InventoryEntryKind.World
            ? InventoryScreenLocale.RoleLockedWorld(entry.Name)
            : InventoryScreenLocale.RoleLockedItem(entry.Name)).Resolve(), DashTheme.Warning);
        return true;
    }

    private void WithdrawRequest(InventoryEntry entry, Lumora.Nexus.Cloud.Cdn.InventoryDeleteMark asked)
        => RunAction(System.Threading.Tasks.Task.Run(() => Inventory.DropDeleteRequestAsync(entry.OwnerId!, asked.Id, entry.Name, mine: true)));

    // link card for a shared folder or item, spawned in front of the user in the focused world
    private void SpawnLinkCard(InventoryEntry entry)
    {
        var world = FocusedWorld;
        if (world == null)
        {
            SetStatus(InventoryScreenLocale.NoWorldManager.Resolve(), DashTheme.Warning);
            return;
        }
        string owner = entry.OwnerId == null ? _myName ?? "you" : Here.OwnerName.Length > 0 ? Here.OwnerName : entry.OwnerId;
        // the same in-world readout as a spawned item, a headset dash hides the card itself while it is open
        var readout = ModelImportIndicator.Show(world, null, SpawnLocale.Spawning, entry.Name);
        if (ShareCard.Spawn(world, entry, owner, out var refusal, card =>
            {
                if (card == null)
                {
                    ModelImportIndicator.Dismiss(readout);
                    return;
                }
                ModelImportIndicator.SetAnchor(readout, card);
                ModelImportIndicator.Hide(readout, SpawnLocale.InFront, SpawnLocale.Spawned);
            }))
        {
            SetStatus(InventoryScreenLocale.LinkCardPlaced(entry.Name).Resolve(), DashTheme.TextDim);
            return;
        }
        Refuse(InventoryScreenLocale.LinkCardRefused(refusal ?? string.Empty), readout);
    }

    private void ShowSyncState()
    {
        var state = _source.SyncStatus;
        _sidebar.SetSync(state.HasValue ? BrowserParts.Truncate(InventorySync.Describe(state.Value), SyncChars) : string.Empty, state is { IsProblem: true });
    }

    // sync events come off their own thread. redraw the line here
    // re-read the folder on add/remove/move or account change, only while the screen is up
    private void OnSyncChanged() => OnUi(() =>
    {
        if (InventorySync.Revision != _listedRevision && Slot.ActiveSelf.Value)
        {
            Reload();
            return;
        }
        ShowSyncState();
        if (Slot.ActiveSelf.Value && InventorySync.TakeNotice() is { } note)
            SetStatus(note, DashTheme.Warning);
    });

    private void SetStatus(string text, in color tint)
    {
        _notice = text;
        _noticeColor = tint;
        ShowLine(text, tint);
    }

    private string DescribeBroken(in InventoryEntry entry)
    {
        int count = entry.MissingParts!.Count;
        bool canFix = !entry.IsLink && (entry.OwnerId == null || _access.CanChange());
        return (canFix ? InventoryPartsLocale.FixOwn(count) : InventoryPartsLocale.FixOther(count)).Resolve();
    }

    private static string DescribeEntry(in InventoryEntry entry)
    {
        if (entry.IsLibrary)
            return InventoryLibraryLocale.Describe(entry.Name, entry.ChildCount).Resolve();
        // each fact is a whole phrase of its own, the dots between them are the only glue
        var facts = new List<string>(4);
        if (entry.IsFolder)
        {
            facts.Add(InventoryScreenLocale.DescribeFolder(entry.Name, entry.ChildCount).Resolve());
        }
        else
        {
            string kind = entry.Kind == InventoryEntryKind.World ? "world" : entry.IsAvatar ? "avatar" : entry.IsImage ? "image" : "item";
            facts.Add(InventoryScreenLocale.DescribeItem(entry.Name, kind, PlayerCulture.Day(entry.ModifiedUtc),
                Inventory.FormatBytes(entry.SizeBytes)).Resolve());
            if (!string.IsNullOrEmpty(entry.SavedByName))
                facts.Add(InventoryScreenLocale.SavedBy(entry.SavedByName).Resolve());
            if (entry.DeleteRequest is { } asked)
                facts.Add(InventoryScreenLocale.AskedToDelete(asked.ByName).Resolve());
        }
        if (entry.IsLink)
            facts.Add((entry.LinkAccess == InventoryAccess.None
                ? InventoryScreenLocale.NoLongerShares(Inventory.OwnerLabel(entry))
                : entry.Link!.Via == Inventory.ShareGroup
                ? InventoryScreenLocale.SharedByVia(Inventory.OwnerLabel(entry), entry.Link.ViaName ?? string.Empty)
                : InventoryScreenLocale.SharedBy(entry.Link.SharedByName is { Length: > 0 } by ? by : Inventory.OwnerLabel(entry))).Resolve());
        else if (entry.IsPublic)
            facts.Add(InventoryScreenLocale.DescribePublic.Resolve());
        else if (entry.ShareCount > 0)
            facts.Add(InventoryScreenLocale.SharedWith(entry.ShareCount).Resolve());
        if (entry.IsFolder && entry.DeleteRequest is { } folderAsked)
            facts.Add(InventoryScreenLocale.AskedToDelete(folderAsked.ByName).Resolve());
        return string.Join(" · ", facts);
    }

    private string DescribeListing()
    {
        if (!_source.SignedIn)
            return string.Empty;
        int folders = 0, worlds = 0, items = 0;
        foreach (var e in _entries)
        {
            if (e.IsFolder) folders++;
            else if (e.Kind == InventoryEntryKind.World) worlds++;
            else items++;
        }
        if (_search.Length > 0)
            return InventoryScreenLocale.Matches(_entries.Count, _search).Resolve();
        string where = PlaceLine();
        if (folders == 0 && worlds == 0 && items == 0)
            return _chain.Count == 1 && Here.IsOwn
                ? InventoryScreenLocale.NothingSavedYet.Resolve()
                : InventoryScreenLocale.FolderEmpty.Resolve() + where;
        var parts = new List<string>(3);
        if (folders > 0) parts.Add(InventoryScreenLocale.Folders(folders).Resolve());
        if (items > 0) parts.Add(InventoryScreenLocale.Items(items).Resolve());
        if (worlds > 0) parts.Add(InventoryScreenLocale.Worlds(worlds).Resolve());
        return string.Join(" · ", parts) + where;
    }

    private static LocaleText SortLabel(Sort sort) => sort switch
    {
        Sort.AToZ => InventoryScreenLocale.SortAToZ,
        Sort.ZToA => InventoryScreenLocale.SortZToA,
        Sort.Newest => InventoryScreenLocale.SortNewest,
        Sort.Oldest => InventoryScreenLocale.SortOldest,
        _ => InventoryScreenLocale.SortByType,
    };

    private void CycleSort()
    {
        _sort = _sort switch
        {
            Sort.AToZ => Sort.ZToA,
            Sort.ZToA => Sort.Newest,
            Sort.Newest => Sort.Oldest,
            Sort.Oldest => Sort.ByType,
            _ => Sort.AToZ,
        };
        InventoryPrefs.Sort = _sort == Sort.AToZ ? string.Empty : _sort.ToString();
        _page = 0;
        ApplyView();
    }

    // by name, one this build does not know reads as the default
    private static Sort SavedSort()
        => Enum.TryParse<Sort>(InventoryPrefs.Sort, ignoreCase: true, out var saved) && Enum.IsDefined(saved) ? saved : Sort.AToZ;

    private bool Passes(in InventoryEntry entry) => _show switch
    {
        Show.Worlds => entry.IsFolder || entry.Kind == InventoryEntryKind.World,
        Show.Items => entry.IsFolder || (entry.Kind == InventoryEntryKind.Item && !entry.IsAvatar),
        Show.Avatars => entry.IsFolder || entry.IsAvatar,
        _ => true,
    };

    // LOADING

    private void Reload()
    {
        if (_contentSlot == null)
            return;
        if (_source is CloudInventorySource && AccountMoved())
            return;
        int serial = ++_loadSerial;
        _listedRevision = InventorySync.Revision;
        if (!_source.SignedIn)
        {
            _entries.Clear();
            _loading = false;
            ApplyView();
            return;
        }
        _loading = true;
        ShowHead();
        // search covers the open root's inventory, own or group
        var task = _search.Length > 0 ? _source.Search(_search, _chain[0].OwnerId) : _source.List(Here);
        bool searching = _search.Length > 0;
        Await(task, listing =>
        {
            if (serial != _loadSerial)
                return;
            _loading = false;
            _entries.Clear();
            _entries.AddRange(listing.Entries);
            if (!searching)
                Listed(listing);
            if (listing.Problem != null)
            {
                _notice = listing.Problem;
                _noticeColor = DashTheme.Warning;
            }
            else if (_source is CloudInventorySource && InventorySync.TakeNotice() is { } note)
            {
                _notice = note;
                _noticeColor = DashTheme.Warning;
            }
            ApplyView();
        });
    }

    // cheap enough to run on every sort or filter press
    private void ApplyView()
    {
        _visible.Clear();
        for (int i = 0; i < _entries.Count; i++)
        {
            if (Passes(_entries[i]))
                _visible.Add(_entries[i]);
        }
        _visible.Sort(CompareEntries);

        if (_selectedId != null && !_visible.Exists(e => e.Id == _selectedId))
            _selectedId = null;

        int worlds = 0, items = 0, avatars = 0;
        foreach (var e in _entries)
        {
            if (e.Kind == InventoryEntryKind.World) worlds++;
            else if (e.IsAvatar) avatars++;
            else if (e.Kind == InventoryEntryKind.Item) items++;
        }
        _sidebar?.SetCount((int)Show.All, _entries.Count);
        _sidebar?.SetCount((int)Show.Worlds, worlds);
        _sidebar?.SetCount((int)Show.Items, items);
        _sidebar?.SetCount((int)Show.Avatars, avatars);

        if (_page > PageCount() - 1) _page = PageCount() - 1;
        if (_page < 0) _page = 0;
        FitContentHeight();

        if (_scroll != null)
            _scroll.AbsolutePosition = float2.Zero;
        _boundFirstRow = -1;
        RelayoutVirtual(force: true);
        RebuildBar();
        _scrollbar?.Refresh();
        World?.RunInUpdates(2, () => _scrollbar?.Refresh());
    }

    private int CompareEntries(InventoryEntry a, InventoryEntry b)
    {
        if (a.IsLibrary != b.IsLibrary)
            return a.IsLibrary ? -1 : 1;
        if (a.IsFolder != b.IsFolder)
            return a.IsFolder ? -1 : 1;
        switch (_sort)
        {
            case Sort.Newest:
            {
                int byTime = b.ModifiedUtc.CompareTo(a.ModifiedUtc);
                if (byTime != 0) return byTime;
                break;
            }
            case Sort.Oldest:
            {
                int byTime = a.ModifiedUtc.CompareTo(b.ModifiedUtc);
                if (byTime != 0) return byTime;
                break;
            }
            case Sort.ByType:
            {
                int byKind = TypeRank(a).CompareTo(TypeRank(b));
                if (byKind != 0) return byKind;
                break;
            }
            case Sort.ZToA:
                return string.Compare(b.Name, a.Name, StringComparison.OrdinalIgnoreCase);
        }
        return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
    }

    private static int TypeRank(in InventoryEntry entry)
    {
        if (entry.IsFolder) return 0;
        if (entry.Kind == InventoryEntryKind.World) return 1;
        return entry.IsAvatar ? 2 : 3;
    }

    private int PageCount() => System.Math.Max(1, (_visible.Count + PageSize - 1) / PageSize);
    private int PageStart => _page * PageSize;
    private int PageLength => System.Math.Min(PageSize, System.Math.Max(0, _visible.Count - PageStart));

    private void PrevPage()
    {
        if (_page <= 0) return;
        _page--;
        _selectedId = null;
        ApplyView();
    }

    private void NextPage()
    {
        if (_page >= PageCount() - 1) return;
        _page++;
        _selectedId = null;
        ApplyView();
    }

    // THE GRID

    private void FitContentHeight()
    {
        int rows = (PageLength + Columns - 1) / Columns;
        if (rows < 1) rows = 1;
        SetContentHeight(rows * InventoryCard.Height + (rows - 1) * CardSpacing + ContentPad * 2f);
    }

    private void SetContentHeight(float height)
    {
        if (_contentRect != null)
            _contentRect.OffsetMin.Value = new float2(0f, -height);
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        ShowDialogCaret();
        FitHead();
        _sidebar?.Tick();
        TickIncoming(delta);
        TickIncomingArt(delta);
        RelayoutVirtual(force: false);
        if (_confirmDeleteLeft > 0f)
        {
            _confirmDeleteLeft -= delta;
            if (_confirmDeleteLeft <= 0f)
            {
                _confirmDeleteLeft = 0f;
                RebuildBar();
            }
        }
        if (_artDirty)
        {
            _artDirty = false;
            bool waiting = false;
            for (int i = 0; i < _pool.Count; i++)
            {
                var card = _pool[i];
                if (!card.Active || card.Kind == InventoryEntryKind.Folder)
                    continue;
                var entry = EntryById(card.Id);
                if (entry.HasValue && !card.ApplyArt(ThumbnailFor(entry.Value)))
                    waiting = true;
            }
            _artWaitLeft -= delta;
            if (waiting && _artWaitLeft > 0f)
                _artDirty = true;
        }
    }

    private void RelayoutVirtual(bool force)
    {
        if (_contentSlot == null || _contentRect == null || _viewportRect == null || _scroll == null)
            return;
        float viewportH = _viewportRect.ArrangedRect.height;
        float contentW = _contentRect.ArrangedRect.width;
        if (viewportH <= LaidOutFloor || contentW <= 0f)
            return;

        int columns = System.Math.Clamp((int)MathF.Floor((contentW - 2f * ContentPad + CardSpacing) / (MinCardWidth + CardSpacing)), 1, MaxColumns);
        if (columns != _columns)
        {
            _columns = columns;
            FitContentHeight();
            force = true;
        }

        float rowStride = InventoryCard.Height + CardSpacing;
        int visibleRows = (int)MathF.Ceiling(viewportH / rowStride) + BufferRows;
        int poolCount = System.Math.Max(1, visibleRows * Columns);
        float cardW = (contentW - 2f * ContentPad - (Columns - 1) * CardSpacing) / Columns;
        if (cardW <= 0f)
            return;
        EnsurePool(poolCount, cardW);

        if (MathF.Abs(cardW - _lastCardW) > 0.5f)
        {
            force = true;
            _lastCardW = cardW;
        }

        float scrollY = _scroll.AbsolutePosition.y;
        int firstRow = (int)MathF.Floor((scrollY - ContentPad) / rowStride);
        if (firstRow < 0) firstRow = 0;
        if (!force && firstRow == _boundFirstRow)
            return;
        if (force)
        {
            for (int i = 0; i < _pool.Count; i++)
                _pool[i].EntryIndex = -1;
        }
        _boundFirstRow = firstRow;

        int start = firstRow * Columns;
        int end = System.Math.Min(PageLength, (firstRow + visibleRows) * Columns);
        for (int e = start; e < end; e++)
        {
            var card = _pool[e % poolCount];
            if (card.EntryIndex == e && card.Active)
                continue;
            var entry = _visible[PageStart + e];
            int row = e / Columns;
            int colIndex = e % Columns;
            card.Place(ContentPad + colIndex * (cardW + CardSpacing), ContentPad + row * rowStride, cardW);
            card.Bind(in entry, e);
            if (!card.ApplyArt(entry.IsFolder ? null : ThumbnailFor(entry)))
                LookAgainForArt();
            PaintCard(card);
        }
        for (int i = 0; i < _pool.Count; i++)
        {
            var card = _pool[i];
            if (card.Active && (card.EntryIndex < start || card.EntryIndex >= end))
                card.Hide();
        }
    }

    private void EnsurePool(int count, float cardW)
    {
        if (_contentSlot == null)
            return;
        while (_pool.Count < count)
        {
            var card = new InventoryCard(_parts, _contentSlot, cardW);
            card.Pressed = OnCardPressed;
            _pool.Add(card);
        }
    }

    private void PaintCard(InventoryCard card)
    {
        bool selected = _selectedId != null && card.Id == _selectedId;
        bool target = _dropTarget != null && card.Id == _dropTarget;
        bool carried = _carried.HasValue && card.Id == _carried.Value.Id;
        card.SetState(selected, target, carried);
        _favourites?.Badge(card.Root, EntryById(card.Id));
    }

    private void RepaintCards()
    {
        for (int i = 0; i < _pool.Count; i++)
        {
            if (_pool[i].Active)
                PaintCard(_pool[i]);
        }
    }

    // downloaded once per hash, then lives in the thumbnail cache
    private IAssetProvider<TextureAsset>? ThumbnailFor(in InventoryEntry entry)
    {
        if (string.IsNullOrEmpty(entry.ThumbnailHash))
            return null;
        string key = "thumb|" + entry.ThumbnailHash;
        var have = _thumbnails.Get(key);
        if (have != null)
            return have;
        if (_thumbnailsAsked.Add(entry.ThumbnailHash!))
        {
            var captured = entry;
            Await(_source.FetchThumbnail(captured), bytes =>
            {
                if (bytes == null || bytes.Length == 0)
                    return;
                _thumbnails.OfferBase64(key, Convert.ToBase64String(bytes), LookAgainForArt);
            });
        }
        return null;
    }

    private void LookAgainForArt()
    {
        _artDirty = true;
        _artWaitLeft = ArtPatience;
    }

    private InventoryEntry? SelectedEntry() => _selectedId == null ? null : EntryById(_selectedId);

    private InventoryEntry? EntryById(string id)
    {
        for (int i = 0; i < _visible.Count; i++)
        {
            if (_visible[i].Id == id)
                return _visible[i];
        }
        return null;
    }

    // one press selects, a second within the double press window opens, folder navigates, item spawns, world opens
    // during a move the pick step takes the press
    private void OnCardPressed(InventoryCard card, UIInteractionContext context)
    {
        if (_carried.HasValue || _busy)
            return;
        var entry = EntryById(card.Id);
        if (!entry.HasValue)
            return;
        _focus = Field.None;
        _mergeOffer = null;
        if (_pickForMove)
        {
            _pickForMove = false;
            BeginCarry(entry.Value, context);
            return;
        }

        var now = DateTime.UtcNow;
        bool second = _lastPressId != null && _lastPressId == card.Id && (now - _lastPress).TotalSeconds <= DoublePressSeconds;
        _lastPress = now;
        _lastPressId = card.Id;
        _confirmDeleteLeft = 0f;

        if (second)
        {
            _lastPressId = null;
            if (RefuseLocked(entry.Value))
                return;
            switch (entry.Value.Kind)
            {
                case InventoryEntryKind.Folder: NavigateInto(entry.Value); break;
                case InventoryEntryKind.Item: SpawnItem(entry.Value); break;
                case InventoryEntryKind.World: OpenWorld(entry.Value); break;
            }
            return;
        }

        _selectedId = card.Id;
        RepaintCards();
        RebuildBar();
    }

    private void ClearSelection()
    {
        if (_selectedId == null || _carried.HasValue || _busy)
            return;
        _selectedId = null;
        _lastPressId = null;
        _confirmDeleteLeft = 0f;
        _mergeOffer = null;
        RepaintCards();
        RebuildBar();
    }

    // MOVE

    private void StartMove()
    {
        if (_carried.HasValue)
        {
            CancelCarry();
            return;
        }
        if (!CanEditHere)
        {
            SetStatus(EditRefusal("move"), DashTheme.Warning);
            return;
        }
        var selected = SelectedEntry();
        if (selected.HasValue)
        {
            BeginCarry(selected.Value, null);
            return;
        }
        _mergeOffer = null;
        _pickForMove = !_pickForMove;
        SetStatus(_pickForMove ? InventoryScreenLocale.PickToMove.Resolve() : DescribeListing(), DashTheme.TextDim);
        RebuildBar();
    }

    private void BeginCarry(InventoryEntry entry, UIInteractionContext? context)
    {
        _carried = entry;
        _mergeOffer = null;
        _dropTarget = null;
        _selectedId = null;
        _confirmDeleteLeft = 0f;
        _catcher!.Slot.ActiveSelf.Value = true;
        _ghost!.Show(entry.Name, (entry.Kind switch
        {
            InventoryEntryKind.Folder => InventoryScreenLocale.KindFolder,
            InventoryEntryKind.World => InventoryScreenLocale.KindWorld,
            _ => entry.IsAvatar ? InventoryScreenLocale.KindAvatar : InventoryScreenLocale.KindItem,
        }).Resolve());
        if (context.HasValue)
            _ghost.MoveTo(context.Value.PointIn(_catcher.Slot));
        var back = Engine.Current?.InputInterface?.Actions?.Menu.Back;
        SetStatus((Input.InputHints.PadNames && back != null ? InventoryScreenLocale.PutBack(Input.InputHints.Name(back)) : InventoryScreenLocale.EscapePutsBack).Resolve(),
            DashTheme.TextDim);
        RepaintCards();
        RebuildBar();
    }

    private void CancelCarry()
    {
        if (!_carried.HasValue)
            return;
        _carried = null;
        _dropTarget = null;
        _pickForMove = false;
        _catcher!.Slot.ActiveSelf.Value = false;
        _ghost!.Hide();
        SetStatus(DescribeListing(), DashTheme.TextDim);
        RepaintCards();
        RebuildBar();
    }

    private void OnCarryMoved(UIInteractionContext context)
    {
        if (!_carried.HasValue || _ghost == null)
            return;
        _ghost.MoveTo(context.PointIn(_catcher?.Slot));
        string? target = FolderCardAt(context.LocalPoint)?.Id;
        if (!string.Equals(target, _dropTarget, StringComparison.Ordinal))
        {
            _dropTarget = target;
            RepaintCards();
        }
    }

    private void OnCarryDropped(UIInteractionContext context)
    {
        if (!_carried.HasValue)
            return;
        var carried = _carried.Value;
        InventoryPlace? target = null;
        var card = FolderCardAt(context.LocalPoint);
        if (card != null && EntryById(card.Id) is { } folder)
        {
            target = new InventoryPlace(folder.TargetOwnerId, folder.TargetId, folder.Name);
        }
        else
        {
            foreach (var (rect, place) in _dropRects)
            {
                if (rect != null && !rect.IsDestroyed && rect.ArrangedRect.Contains(context.PointIn(rect.Slot)))
                {
                    target = place;
                    break;
                }
            }
            if (target == null && _sidebar != null)
                target = _sidebar.DropPlaceAt(context);
        }

        _carried = null;
        _dropTarget = null;
        _catcher!.Slot.ActiveSelf.Value = false;
        _ghost!.Hide();
        if (target == null)
        {
            SetStatus(DescribeListing(), DashTheme.TextDim);
            RepaintCards();
            RebuildBar();
            return;
        }
        RunMove(carried, target.Value);
    }

    // a folder landing on one with the same name comes back as a merge offer, the bar shows it until taken, cancelled
    // or navigated away
    // anything else runs like any other change
    private void RunMove(InventoryEntry carried, InventoryPlace target)
    {
        if (_busy)
            return;
        _busy = true;
        SetStatus(InventoryScreenLocale.Working.Resolve(), DashTheme.TextDim);
        Await(_source.Move(carried, target), result =>
        {
            _busy = false;
            if (!result.Ok && result.Code == Inventory.NameTakenCode && carried.IsFolder && !carried.IsLink)
            {
                _mergeOffer = (carried, target);
                _notice = null;
                RebuildBar();
                return;
            }
            Finished(result);
        });
    }

    private void AddMergeOffer(Slot tools)
    {
        AddBarButton(tools, InventoryFolderLocale.MergeButton, AccentColor, ConfirmMerge);
        AddBarButton(tools, InventoryFolderLocale.Cancel, TabFill, CancelMerge);
    }

    private void ConfirmMerge()
    {
        if (_mergeOffer is not { } offer || _busy)
            return;
        _mergeOffer = null;
        RunAction(_source.Merge(offer.Folder, offer.Target));
    }

    private void CancelMerge()
    {
        if (_mergeOffer == null)
            return;
        _mergeOffer = null;
        SetStatus(DescribeListing(), DashTheme.TextDim);
        RebuildBar();
    }

    private InventoryCard? FolderCardAt(in float2 point)
    {
        var canvas = Slot.GetComponentInParents<Canvas>();
        if (canvas == null || _viewportRect == null || !_viewportRect.ArrangedRect.Contains(canvas.CanvasPointToLocal(_viewportRect.Slot, point)))
            return null;
        for (int i = 0; i < _pool.Count; i++)
        {
            var card = _pool[i];
            if (!card.Active || card.Kind != InventoryEntryKind.Folder)
                continue;
            if (_carried.HasValue && card.Id == _carried.Value.Id)
                continue;
            if (card.Contains(point, canvas.ScrollOffsetOf(card.Root)))
                return card;
        }
        return null;
    }

    // ACTIONS

    private void RunAction(Task<InventoryResult> task)
    {
        if (_busy)
            return;
        _busy = true;
        SetStatus(InventoryScreenLocale.Working.Resolve(), DashTheme.TextDim);
        Await(task, result =>
        {
            _busy = false;
            Finished(result);
        });
    }

    private void Finished(in InventoryResult result)
    {
        _notice = result.Message;
        _noticeColor = result.Ok ? DashTheme.TextDim : DashTheme.Warning;
        if (result.Ok)
        {
            _selectedId = null;
            Reload();
        }
        else
        {
            RebuildBar();
        }
    }

    private void DeleteSelected()
    {
        var selected = SelectedEntry();
        if (!selected.HasValue)
            return;
        if (_confirmDeleteLeft <= 0f)
        {
            _confirmDeleteLeft = ConfirmSeconds;
            bool asks = AsksToDelete(selected.Value);
            SetStatus((asks
                ? InventoryScreenLocale.ConfirmAskGroup(selected.Value.Name)
                : selected.Value.IsLink
                ? InventoryScreenLocale.ConfirmTakeOut(selected.Value.Name, Inventory.OwnerLabel(selected.Value))
                : selected.Value.IsFolder
                ? InventoryScreenLocale.ConfirmDeleteFolder(selected.Value.Name)
                : InventoryScreenLocale.ConfirmDelete(selected.Value.Name)).Resolve(), DashTheme.Warning);
            RebuildBar();
            return;
        }
        _confirmDeleteLeft = 0f;
        RunAction(_source.Delete(selected.Value));
    }

    private World? FocusedWorld => Lumora.Core.Engine.Current?.WorldManager?.FocusedWorld;

    private bool CanSpawnHere(World world, out LocaleText refusal)
    {
        refusal = default;
        if (!world.AllowsItemSpawning
            || world.DataModelPermissions?.AllowsDomain(world.LocalUser, DataModelPermissionDomain.Spawn) == false)
        {
            refusal = InventoryScreenLocale.NoSpawning;
            return false;
        }
        return true;
    }

    private float3 SpawnPosition(World world)
    {
        var userRoot = world.LocalUser?.Root;
        return userRoot?.HeadSlot != null
            ? userRoot.HeadPosition + userRoot.HeadRotation * (float3.Backward * 1.0f)
            : new float3(0f, 1f, 0f);
    }

    // fetch on a task, load on the world thread once the file is here
    // the readout appears in the world on press and moves in front of the item once it exists, counting meshes in -xlinka
    private void SpawnItem(InventoryEntry entry) => FetchWithReadout(entry, SpawnLocale.Spawning, (world, path, readout) =>
    {
        if (!CanSpawnHere(world, out var refusal))
        {
            Refuse(refusal, readout);
            return;
        }
        LoadFetched(world, path, entry.Name, readout, spawned => spawned.GlobalPosition = SpawnPosition(world), spawned =>
        {
            InspectorUndo.Record(world, SlotExistenceUndoBatch.Created(world, new[] { spawned }, UndoLocale.SpawnItem));
            // noted so putting it on by hand later still counts as this entry
            if (entry.IsAvatar)
                AvatarWear.Note(OwnParts.Component<Lumora.Core.Components.Avatar.AvatarForm>(spawned)?.Slot ?? spawned, entry);
            ModelImportIndicator.Follow(readout, spawned, SpawnLocale.InFront, SpawnLocale.Spawned);
            TellLater(InventoryScreenLocale.InFront(entry.Name).Resolve(), DashTheme.TextDim);
        });
    });

    // the item goes in on its own worlds update. this screen updates in another world and the targets sync thread
    // can hold its lock right then, a write from here got refused mid spawn -xlinka
    // done runs on the target world, anything it tells this screen goes through TellLater
    private void LoadFetched(World world, string path, string name, object? readout, Action<Slot>? placed, Action<Slot> done)
    {
        Await(Task.Run(() => Inventory.ReadItem(path)), tree =>
        {
            if (tree == null || world.IsDestroyed)
            {
                Refuse(InventoryScreenLocale.CouldNotLoad(name), readout);
                return;
            }
            world.RunSynchronously(() =>
            {
                var spawned = !world.IsDestroyed
                    ? Inventory.LoadItemStaged(world, tree, name, placed, loaded =>
                    {
                        if (loaded == null)
                            RefuseLater(InventoryScreenLocale.CouldNotLoad(name), readout);
                        else
                            done(loaded);
                    })
                    : null;
                if (spawned == null)
                    RefuseLater(InventoryScreenLocale.CouldNotLoad(name), readout);
            });
        }, why => ModelImportIndicator.Fail(LocaleText.Plain(why), readout));
    }

    private void TellLater(string text, color tint) => OnUi(() => SetStatus(text, tint));

    private void RefuseLater(LocaleText why, object? readout) => OnUi(() => Refuse(why, readout));

    // packed on its own worlds update for the same reason as LoadFetched, the copy is read there and its saving
    // reactions run there -xlinka
    private static Task<InventoryResult> SaveInWorld(World world, Func<Task<InventoryResult>> save)
    {
        if (world == null || world.IsDisposed || world.IsDestroyed)
            return Task.FromResult(InventoryResult.Failure(InventoryScreenLocale.WorldGone.Resolve()));
        var packed = new TaskCompletionSource<Task<InventoryResult>>(TaskCreationOptions.RunContinuationsAsynchronously);
        world.RunSynchronously(() =>
        {
            try
            {
                packed.TrySetResult(world.IsDestroyed
                    ? Task.FromResult(InventoryResult.Failure(InventoryScreenLocale.WorldGone.Resolve()))
                    : save());
            }
            catch (Exception ex)
            {
                packed.TrySetException(ex);
            }
        });
        return packed.Task.Unwrap();
    }

    // the avatars page goes through here too. only the fetch holds the screen, loading it doesnt
    private void EquipItem(InventoryEntry entry)
    {
        if (_busy || World is not { } ui)
            return;
        _busy = true;
        AvatarWear.Start(ui, entry, report =>
        {
            if (IsDestroyed)
                return;
            if (report.Step != AvatarWear.Step.Fetching)
                _busy = false;
            if (report.Step != AvatarWear.Step.PuttingOn)
                SetStatus(report.Words.Resolve(), report.Step == AvatarWear.Step.Refused ? DashTheme.Warning : DashTheme.TextDim);
        }, (wanted, _) => _source.FetchToCache(wanted));
    }

    private void Refuse(in LocaleText why, object? readout)
    {
        SetStatus(why.Resolve(), DashTheme.Warning);
        ModelImportIndicator.Fail(why, readout);
    }

    private void OpenWorld(InventoryEntry entry) => FetchThen(entry, (_, path) =>
    {
        var manager = Lumora.Core.Engine.Current?.WorldManager;
        if (manager == null)
        {
            SetStatus(InventoryScreenLocale.NoWorldManager.Resolve(), DashTheme.Warning);
            return;
        }
        var world = manager.OpenSavedWorld(path, entry.Name, fromCloudRecord: true, loaded: opened =>
        {
            if (!entry.IsLink)
                Lumora.Core.PublishedWorlds.FollowSave(opened, entry.Id);
        });
        if (world != null && !entry.IsLink && _access.CanChange())
        {
            world.SavedItemId = entry.Id;
            world.SavedItemAccount = Lumora.Core.InventorySync.Account;
            world.SavedItemName = entry.Name;
            world.SavedItemFolder = entry.FolderId;
            world.SavedItemOwner = entry.OwnerId;
            world.SavedItemVersion = entry.Version > 0 ? entry.Version : null;
        }
        SetStatus((world != null ? InventoryScreenLocale.Opened(entry.Name) : InventoryScreenLocale.CouldNotOpen(entry.Name)).Resolve(),
            world != null ? DashTheme.TextDim : DashTheme.Warning);
    });

    private static readonly LocaleText WorldsPublishLabel = "Worlds.Published.Publish".AsLocale("Publish");

    private void PublishWorld(InventoryEntry entry)
    {
        var dash = _dashboard;
        if (dash == null)
            return;
        foreach (var screen in dash.Screens)
        {
            if (screen is not WorldsScreen worlds)
                continue;
            dash.SwitchTo(worlds);
            worlds.OpenPublishForEntry(entry);
            return;
        }
    }

    private void SpawnWorldOrb(InventoryEntry entry)
    {
        var world = FocusedWorld;
        if (world == null)
        {
            SetStatus(InventoryScreenLocale.NoWorldManager.Resolve(), DashTheme.Warning);
            return;
        }
        if (!WorldLink.CanSpawnIn(world, out var refused))
        {
            SetStatus(InventoryScreenLocale.OrbRefused(refused ?? InventoryScreenLocale.Refused.Resolve()).Resolve(), DashTheme.Warning);
            return;
        }
        var client = Lumora.Core.Engine.Current?.CDNClient;
        string owner = entry.OwnerId ?? Lumora.Core.InventorySync.Account ?? string.Empty;
        StartTask(async () =>
        {
            Lumora.Nexus.Cloud.Cdn.PublishedWorldInfo? published = null;
            if (client != null && !entry.IsLink)
            {
                var found = await client.GetPublishedWorldsFromItem(entry.Id);
                if (found.Success && found.Data?.Items is { Count: > 0 } items)
                    published = items[0];
            }
            await WorldContext.ToWorld();
            if (IsDestroyed)
                return;
            string? reason;
            bool queued = published != null
                ? WorldOrb.SpawnForPublished(world, published, out reason)
                : WorldOrb.SpawnForSavedItem(world, entry, owner, out reason);
            SetStatus((queued ? InventoryScreenLocale.OrbPlaced(entry.Name)
                : InventoryScreenLocale.OrbRefused(reason ?? InventoryScreenLocale.Refused.Resolve())).Resolve(),
                queued ? DashTheme.TextDim : DashTheme.Warning);
        });
    }

    private void FetchThen(InventoryEntry entry, Action<World, string> then)
        => Fetch(entry, default, (world, path, _) => then(world, path));

    private void FetchWithReadout(InventoryEntry entry, LocaleText readout, Action<World, string, object?> then)
        => Fetch(entry, readout, then);

    // with a readout title the in-world readout shows from fetch start and goes red with the reason on failure, not
    // stuck on fetching
    private void Fetch(InventoryEntry entry, LocaleText readoutTitle, Action<World, string, object?> then)
    {
        if (_busy)
            return;
        var world = FocusedWorld;
        if (world == null)
        {
            SetStatus(InventoryScreenLocale.NoWorldManager.Resolve(), DashTheme.Warning);
            return;
        }
        _busy = true;
        SetStatus(InventoryScreenLocale.Fetching(entry.Name).Resolve(), DashTheme.TextDim);
        object? readout = null;
        if (!readoutTitle.IsEmpty)
        {
            readout = ModelImportIndicator.Show(world, null, readoutTitle, entry.Name);
            ModelImportIndicator.Report(new ImportProgress(ImportStage.Fetching, 0.1f), readout);
        }
        Await(_source.FetchToCache(entry), fetched =>
        {
            _busy = false;
            if (fetched.path == null)
            {
                Refuse(fetched.problem != null ? LocaleText.Plain(fetched.problem) : InventoryScreenLocale.DownloadFailed, readout);
                return;
            }
            var target = FocusedWorld ?? world;
            if (target.IsDestroyed)
            {
                Refuse(InventoryScreenLocale.WorldGone, readout);
                return;
            }
            // landed in another world, the readout follows the item there
            if (readout != null && !ReferenceEquals(target, world))
            {
                ModelImportIndicator.Dismiss(readout);
                readout = ModelImportIndicator.Show(target, null, readoutTitle, entry.Name);
            }
            then(target, fetched.path, readout);
        }, why => ModelImportIndicator.Fail(LocaleText.Plain(why), readout));
    }

    // everything copyable in either hand, saved into the open folder, or the own root when this folder isn't writable
    private void SaveHeld()
    {
        if (_busy || RefusedForEmail())
            return;
        var world = FocusedWorld;
        var root = world?.LocalUser?.Root;
        if (world == null || root == null)
        {
            SetStatus(InventoryScreenLocale.NoWorldManager.Resolve(), DashTheme.Warning);
            return;
        }
        var slots = new List<Slot>();
        foreach (var grabber in OwnParts.Components<Lumora.Core.Components.Interaction.Grabber>(root.Slot))
        {
            foreach (var grabbable in grabber.GrabbedObjects)
            {
                var slot = (grabbable as Component)?.Slot;
                if (slot != null && !slot.IsDestroyed)
                    slots.Add(slot);
            }
        }
        if (slots.Count == 0)
        {
            SetStatus(InventoryScreenLocale.NothingHeld.Resolve(), DashTheme.TextDim);
            return;
        }
        var uploads = new List<Task<InventoryResult>>();
        int refused = 0;
        string? lastRefusal = null;
        var place = SaveHere(out var notice);
        foreach (var heldSlot in slots)
        {
            // a card from the inspector saves the slot it names, not itself - xlinka
            var slot = ReferenceGrip.SavedFor(heldSlot);
            if (slot == null || Lumora.Core.Components.Interaction.GrabSaveBlock.BlocksInventorySave(slot))
            {
                refused++;
                lastRefusal = InventoryScreenLocale.NotSaveable.Resolve();
                continue;
            }
            if (!Components.ItemProtection.AllowsSaveCopy(slot, world.LocalUser, out var reason))
            {
                refused++;
                lastRefusal = reason ?? InventoryScreenLocale.NotAllowed.Resolve();
                continue;
            }
            var held = slot;
            uploads.Add(SaveInWorld(world, () => _source.SaveItem(held, held.Name, place)));
        }
        if (uploads.Count == 0)
        {
            SetStatus(InventoryScreenLocale.NothingSaved(lastRefusal ?? string.Empty).Resolve(), DashTheme.Warning);
            return;
        }
        _busy = true;
        SetStatus(InventoryScreenLocale.Saving(uploads.Count).Resolve(), DashTheme.TextDim);
        int refusedCount = refused;
        string? refusalText = lastRefusal;
        Await(Task.WhenAll(uploads), results =>
        {
            _busy = false;
            int saved = 0;
            string? failure = null;
            foreach (var r in results)
            {
                if (r.Ok) saved++; else failure = r.Message;
            }
            string line = InventoryScreenLocale.SavedHere(saved).Resolve();
            if (notice != null)
                line = saved == 1 ? notice
                    : (saved > 1 ? InventoryScreenLocale.NoticeCount(notice.TrimEnd('.'), saved) : InventoryScreenLocale.SavedToInventory(saved)).Resolve();
            if (failure != null)
                line += " " + InventoryScreenLocale.OneFailed(failure).Resolve();
            if (refusedCount > 0)
                line += " " + InventoryScreenLocale.SomeRefused(refusedCount, refusalText ?? string.Empty).Resolve();
            _notice = line;
            _noticeColor = saved == 0 || notice != null ? DashTheme.Warning : DashTheme.TextDim;
            Reload();
        });
    }

    // worn avatar saved as is. its socket is outside the avatar tree, so the upload has no link to it and the copy
    // comes back unworn
    private void SaveAvatar()
    {
        if (_busy || RefusedForEmail())
            return;
        var world = FocusedWorld;
        var manager = world?.LocalUser?.Root?.GetRegisteredComponent<Lumora.Core.Components.Avatar.AvatarEquipManager>();
        var avatar = manager?.CurrentAvatar.Target;
        if (world == null || avatar == null || avatar.IsDestroyed)
        {
            SetStatus(InventoryScreenLocale.NoAvatar.Resolve(), DashTheme.Warning);
            return;
        }
        if (!Components.ItemProtection.AllowsSaveCopy(avatar, world.LocalUser, out var reason))
        {
            SetStatus(InventoryScreenLocale.AvatarRefused(reason ?? InventoryScreenLocale.NotAllowed.Resolve()).Resolve(), DashTheme.Warning);
            return;
        }
        // a Market copy stays as it came, a save of it always goes in as a new item
        if (Lumora.Core.AvatarWear.OwnItem(world) is not { Market: false } own)
        {
            SaveAvatarNew(world, avatar);
            return;
        }
        var ask = new ModalRequest
        {
            Title = InventoryScreenLocale.SaveAvatarAsk,
            Message = InventoryScreenLocale.SaveAvatarAskBody(own.Name),
            Invoker = Slot,
            CancelIndex = 0,
            DefaultIndex = 2,
            Completed = result =>
            {
                if (IsDestroyed || _busy || avatar.IsDestroyed)
                    return;
                if (result.Index == 1)
                    SaveAvatarNew(world, avatar);
                else if (result.Index == 2)
                    SaveAvatarTo(world, avatar, null, () => _source.SaveItemOver(avatar, own.Name, own.Place, own.Id));
            },
        };
        ask.AddOption(InventoryScreenLocale.Cancel);
        ask.AddOption(InventoryScreenLocale.SaveAvatarSecond);
        ask.AddOption(InventoryScreenLocale.SaveAvatarUpdate, ModalOptionStyle.Accent);
        ModalHost.For(Slot)?.Open(ask);
    }

    private void SaveAvatarNew(World world, Slot avatar)
    {
        var place = SaveHere(out var notice);
        SaveAvatarTo(world, avatar, notice, async () =>
        {
            var result = await _source.SaveItem(avatar, avatar.Name, place).ConfigureAwait(false);
            if (result.Ok && place.IsOwn)
                Lumora.Core.AvatarWear.NoteSaved(avatar, result.ItemId, avatar.Name, place.FolderId);
            return result;
        });
    }

    private void SaveAvatarTo(World world, Slot avatar, string? notice, Func<Task<InventoryResult>> save)
    {
        _busy = true;
        SetStatus(InventoryScreenLocale.SavingAvatar.Resolve(), DashTheme.TextDim);
        Await(SaveInWorld(world, save), result =>
        {
            _busy = false;
            _notice = notice != null && result.Ok ? Inventory.WentToOwn(notice, result.Message) : result.Message;
            _noticeColor = result.Ok && notice == null ? DashTheme.TextDim : DashTheme.Warning;
            Reload();
        });
    }

    // DIALOG: one text field, used for a new folders name and for renaming

    private void BuildDialog(Slot root)
    {
        _dialogRoot = root.AddSlot("Dialog");
        BrowserParts.Fill(_dialogRoot.AttachComponent<RectTransform>());
        _dialogRoot.AttachComponent<SkipLayout>();
        _dialogRoot.ActiveSelf.Value = false;

        var backdrop = _dialogRoot.AddSlot("Backdrop");
        BrowserParts.Fill(backdrop.AttachComponent<RectTransform>());
        // cards are separate chunks so overlay bands keep scrim and panel above every card -xlinka
        backdrop.AttachComponent<DrawBatchRoot>().OverlayLevel = 1;
        // Button before Image, a button attached after an image nicks its tint as a hover ramp and the whole
        // fucking window lights grey under the cursor -xlinka
        backdrop.AttachComponent<Button>().Clicked += (_, _) => CloseDialog();
        backdrop.AttachComponent<Image>().Tint.Value = DashTheme.ModalScrim;

        var panel = _dialogRoot.AddSlot("Panel");
        var panelRect = panel.AttachComponent<RectTransform>();
        panelRect.AnchorMin.Value = new float2(0.5f, 0.5f);
        panelRect.AnchorMax.Value = new float2(0.5f, 0.5f);
        panelRect.OffsetMin.Value = new float2(-220f, -92f);
        panelRect.OffsetMax.Value = new float2(220f, 92f);
        panel.AttachComponent<DrawBatchRoot>().OverlayLevel = 2;
        BrowserParts.Panel(panel, DashTheme.Panel, DashTheme.RadiusCard, DashTheme.Outline, 1.5f);
        panel.AttachComponent<Button>();

        var title = panel.AddSlot("Title");
        BrowserParts.PinTop(title.AttachComponent<RectTransform>(), 16f, 26f, 20f);
        _dialogTitle = _parts.Label(title, string.Empty, DashTheme.FontHeading, DashTheme.Text, BrowserParts.Weight.Bold);
        _dialogTitle.HorizontalAlignment.Value = TextHorizontalAlignment.Left;

        var well = panel.AddSlot("Well");
        BrowserParts.PinTop(well.AttachComponent<RectTransform>(), 54f, DashTheme.ControlHeight, 20f);
        BrowserParts.Panel(well, DashTheme.Field, DashTheme.RadiusControl, Hue, 1.5f);
        well.AttachComponent<Button>().Clicked += (_, _) => _focus = Field.Dialog;
        var wellText = well.AddSlot("Text");
        var wellTextRect = wellText.AttachComponent<RectTransform>();
        BrowserParts.Fill(wellTextRect);
        wellTextRect.OffsetMin.Value = new float2(12f, 0f);
        wellTextRect.OffsetMax.Value = new float2(-12f, 0f);
        _dialogText = _parts.Label(wellText, string.Empty, DashTheme.FontBody, DashTheme.Text, BrowserParts.Weight.Regular);
        _dialogText.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        _dialogText.CaretColor.Value = DashTheme.Text;

        var problem = panel.AddSlot("Problem");
        BrowserParts.PinTop(problem.AttachComponent<RectTransform>(), 96f, 20f, 20f);
        _dialogError = _parts.Label(problem, string.Empty, DashTheme.FontSmall, DashTheme.Warning, BrowserParts.Weight.Regular);
        _dialogError.HorizontalAlignment.Value = TextHorizontalAlignment.Left;

        var buttons = panel.AddSlot("Buttons");
        BrowserParts.PinBottom(buttons.AttachComponent<RectTransform>(), 14f, DashTheme.ControlHeight, 20f);
        var buttonRow = buttons.AttachComponent<HorizontalLayout>();
        buttonRow.Spacing.Value = 8f;
        buttonRow.StretchWidth.Value = false;
        buttonRow.StretchHeight.Value = true;
        var fill = buttons.AddSlot("Fill");
        fill.AttachComponent<RectTransform>();
        fill.AttachComponent<LayoutElement>().FlexibleWidth.Value = 1f;
        AddBarButton(buttons, InventoryScreenLocale.Cancel, TabFill, CloseDialog);
        AddBarButton(buttons, InventoryScreenLocale.Ok, AccentColor, ConfirmDialog);
    }

    private void OpenDialog(DialogKind kind)
    {
        if (_dialogRoot == null || !_source.SignedIn)
            return;
        if (_carried.HasValue)
            CancelCarry();
        var selected = SelectedEntry();
        if (kind == DialogKind.Rename && !selected.HasValue)
            return;
        if (kind == DialogKind.NewFolder && !CanEditHere)
        {
            SetStatus(EditRefusal("folder"), DashTheme.Warning);
            return;
        }
        if (kind == DialogKind.Rename && !selected!.Value.IsKeptLink && !CanEditHere)
        {
            SetStatus(EditRefusal("rename"), DashTheme.Warning);
            return;
        }
        CloseShare();
        _mergeOffer = null;
        _dialog = kind;
        _dialogBuffer = kind == DialogKind.Rename ? selected!.Value.Name : string.Empty;
        _dialogProblem = null;
        _focus = Field.Dialog;
        BrowserParts.SetText(_dialogTitle, (kind switch
        {
            DialogKind.Rename => InventoryScreenLocale.RenameTitle(BrowserParts.Truncate(selected!.Value.Name, 24)),
            DialogKind.AddLink => InventoryScreenLocale.AddLinkTitle(BrowserParts.Truncate(LinkHome.Name, 18)),
            _ => InventoryScreenLocale.NewFolderTitle(BrowserParts.Truncate(FolderName, 22)),
        }).Resolve());
        UpdateDialog();
        _dialogRoot.ActiveSelf.Value = true;
        MarkDirty();
    }

    private void CloseDialog()
    {
        if (_dialogRoot == null || _dialog == DialogKind.None)
            return;
        _dialog = DialogKind.None;
        _focus = Field.None;
        _dialogRoot.ActiveSelf.Value = false;
        MarkDirty();
    }

    // the name box keeps its own text so the label draws the caret, at the end of whats typed where the next letter
    // goes, before the dim hint while empty, gone whenever the box doesnt have the keys -xlinka
    private const int LinkShown = 44;

    private void ShowDialogCaret()
    {
        if (_dialogText == null)
            return;
        int at = -1;
        if (_dialog != DialogKind.None && _focus == Field.Dialog)
            at = _dialogBuffer.Length == 0 ? 0 : _dialog == DialogKind.AddLink && _dialogBuffer.Length > LinkShown ? LinkShown : _dialogBuffer.Length;
        if (_dialogText.CaretPosition.Value != at)
            _dialogText.CaretPosition.Value = at;
    }

    private void UpdateDialog()
    {
        bool empty = _dialogBuffer.Length == 0;
        string shown = _dialog == DialogKind.AddLink && _dialogBuffer.Length > LinkShown ? "…" + _dialogBuffer[^(LinkShown - 1)..] : _dialogBuffer;
        BrowserParts.SetText(_dialogText, empty ? (_dialog == DialogKind.AddLink ? Inventory.LinkPrefix + "…" : InventoryScreenLocale.NameHint.Resolve()) : shown);
        if (_dialogText != null)
            BrowserParts.SetColor(_dialogText.Color, empty ? DashTheme.TextDim : DashTheme.Text);
        BrowserParts.SetText(_dialogError, _dialogProblem ?? string.Empty);
        MarkDirty();
    }

    private void ConfirmDialog()
    {
        if (_dialog == DialogKind.None || _busy)
            return;
        string name = _dialogBuffer.Trim();
        if (_dialog != DialogKind.AddLink && !Inventory.ValidName(name, out var error))
        {
            _dialogProblem = error;
            UpdateDialog();
            return;
        }
        Task<InventoryResult> task;
        if (_dialog == DialogKind.NewFolder)
        {
            task = _source.CreateFolder(Here, name);
        }
        else if (_dialog == DialogKind.AddLink)
        {
            task = _source.AddLink(name, LinkHome.FolderId);
        }
        else
        {
            var selected = SelectedEntry();
            if (!selected.HasValue)
            {
                CloseDialog();
                return;
            }
            task = _source.Rename(selected.Value, name);
        }
        _busy = true;
        BrowserParts.SetText(_dialogError, InventoryScreenLocale.Working.Resolve());
        Await(task, result =>
        {
            _busy = false;
            if (!result.Ok)
            {
                _dialogProblem = result.Message;
                UpdateDialog();
                return;
            }
            CloseDialog();
            _notice = result.Message;
            _noticeColor = DashTheme.TextDim;
            _selectedId = null;
            Reload();
        });
    }

    // KEYS

    public void ShowAvatars() => PickShow(Show.Avatars);

    public void ShowEverything() => PickShow(Show.All);

    public bool ShowingAvatars => _show == Show.Avatars;

    private void PickShow(Show show)
    {
        _ = ContentSlot;
        _show = show;
        _sidebar?.SelectFilter((int)show);
        _page = 0;
        ApplyView();
    }

    public bool HasFieldFocus => _focus == Field.Search || (_focus == Field.Dialog && _dialog != DialogKind.None);
    public string? CopyText => _focus == Field.Search ? _search : HasFieldFocus ? _dialogBuffer : null;
    public Lumora.Core.Input.KeyboardField FocusedField => _focus == Field.Search
        ? new Lumora.Core.Input.KeyboardField(1, Lumora.Core.Input.KeyboardFieldKind.Text, _searchCell, _search.Length, SearchMax)
        : HasFieldFocus
            ? new Lumora.Core.Input.KeyboardField(2 + (int)_dialog, Lumora.Core.Input.KeyboardFieldKind.Text, _dialogText?.Slot, _dialogBuffer.Length, DialogMax)
            : default;

    private int DialogMax => _dialog == DialogKind.AddLink ? 200 : 64;

    public bool ConsumeChar(char c)
    {
        if (_focus == Field.Dialog && _dialog != DialogKind.None)
        {
            if (char.IsControl(c) || _dialogBuffer.Length >= DialogMax)
                return true;
            _dialogBuffer += c;
            _dialogProblem = null;
            UpdateDialog();
            return true;
        }
        if (_focus == Field.Search)
        {
            if (char.IsControl(c) || _search.Length >= SearchMax)
                return true;
            _search += c;
            _selectedId = null;
            _page = 0;
            Reload();
            return true;
        }
        return false;
    }

    public bool ConsumeBackspace()
    {
        if (_focus == Field.Dialog && _dialog != DialogKind.None)
        {
            if (_dialogBuffer.Length > 0)
            {
                _dialogBuffer = Lumora.Core.Input.TextElements.RemoveLast(_dialogBuffer);
                UpdateDialog();
            }
            return true;
        }
        if (_focus == Field.Search)
        {
            if (_search.Length > 0)
            {
                _search = Lumora.Core.Input.TextElements.RemoveLast(_search);
                Reload();
            }
            return true;
        }
        return false;
    }

    public bool ConsumeEnter()
    {
        if (_dialog != DialogKind.None)
        {
            ConfirmDialog();
            return true;
        }
        if (_focus == Field.Search)
        {
            _focus = Field.None;
            RebuildBar();
            return true;
        }
        if (_mergeOffer != null)
        {
            ConfirmMerge();
            return true;
        }
        return false;
    }

    public bool ConsumeEscape()
    {
        if (_dialog != DialogKind.None)
        {
            CloseDialog();
            return true;
        }
        if (_shareOpen)
        {
            CloseShare();
            return true;
        }
        if (_requestsOpen)
        {
            CloseRequests();
            return true;
        }
        if (_incomingOpen)
        {
            CloseIncoming();
            return true;
        }
        if (_mergeOffer != null)
        {
            CancelMerge();
            return true;
        }
        if (_carried.HasValue || _pickForMove)
        {
            _pickForMove = false;
            CancelCarry();
            RebuildBar();
            return true;
        }
        if (_focus == Field.Search || _search.Length > 0)
        {
            _focus = Field.None;
            _search = string.Empty;
            Reload();
            return true;
        }
        if (_selectedId != null)
        {
            _selectedId = null;
            RepaintCards();
            RebuildBar();
            return true;
        }
        return false;
    }
}
