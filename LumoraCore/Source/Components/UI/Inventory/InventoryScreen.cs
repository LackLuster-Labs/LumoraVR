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
    private const float BarHeight = 40f;
    private const float BarGap = DashTheme.Gap;
    private const float ControlTextInset = 12f;
    private const float HereMinWidth = 80f;
    private const float StatusHeight = 30f;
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
    private const float SyncWidth = 280f;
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
    private float _barNavMin;
    private float _barToolsMin;
    private float _barToolsPref;
    private int _barRows = 1;
    private Slot? _statusRow;
    private Text? _status;
    private Text? _syncLine;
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
        var col = root.AttachComponent<VerticalLayout>();
        col.Spacing.Value = DashTheme.Gap;
        col.PaddingLeft.Value = DashTheme.GapLarge;
        col.PaddingRight.Value = DashTheme.GapLarge;
        col.PaddingTop.Value = DashTheme.GapLarge;
        col.PaddingBottom.Value = DashTheme.GapLarge;
        col.StretchWidth.Value = true;
        col.StretchHeight.Value = false;

        var thumbHost = Slot.AddSlot("Thumbnails");
        _thumbnails = new ThumbnailCache(this, thumbHost);

        // two strips, location and actions, FitBar puts them side by side or stacks them
        _bar = root.AddSlot("Bar");
        _bar.AttachComponent<RectTransform>();
        BrowserParts.Height(_bar, BarHeight);

        Rule(root, DashTheme.Divider);
        BuildVerifyRow(root);

        var body = root.AddSlot("Body");
        body.AttachComponent<RectTransform>();
        var bodyElement = body.AttachComponent<LayoutElement>();
        bodyElement.FlexibleWidth.Value = 1f;
        bodyElement.FlexibleHeight.Value = 1f;
        bodyElement.MinHeight.Value = 200f;
        var bodyLayout = body.AttachComponent<HorizontalLayout>();
        bodyLayout.Spacing.Value = DashTheme.GapLarge;
        bodyLayout.StretchWidth.Value = false;
        bodyLayout.StretchHeight.Value = true;

        _sidebar = new InventorySidebar(_parts, body, () => OpenDialog(DialogKind.NewFolder), () => OpenDialog(DialogKind.AddLink));
        _sidebar.StepPicked += NavigateBackTo;
        _sidebar.RootPicked += OpenRoot;
        _sidebar.RequestsPicked += OpenRequests;
        _sidebar.IncomingPicked += OpenIncoming;
        _sidebar.FilterPicked += id => { _show = (Show)id; _sidebar.SelectFilter(id); _page = 0; ApplyView(); };
        _sidebar.AddFilter((int)Show.All, InventoryScreenLocale.ShowAll);
        _sidebar.AddFilter((int)Show.Worlds, InventoryScreenLocale.ShowWorlds);
        _sidebar.AddFilter((int)Show.Items, InventoryScreenLocale.ShowItems);
        _sidebar.AddFilter((int)Show.Avatars, InventoryScreenLocale.ShowAvatars);
        _sidebar.SelectFilter((int)_show);
        RebuildRoots();

        var railEdge = body.AddSlot("RailEdge");
        railEdge.AttachComponent<RectTransform>();
        var railEdgeElement = railEdge.AttachComponent<LayoutElement>();
        railEdgeElement.MinWidth.Value = 1f;
        railEdgeElement.PreferredWidth.Value = 1f;
        railEdgeElement.FlexibleWidth.Value = 0f;
        railEdgeElement.FlexibleHeight.Value = 1f;
        railEdge.AttachComponent<Image>().Tint.Value = DashTheme.OutlineStrong;

        BuildViewport(body);

        Rule(root, DashTheme.Divider);

        _statusRow = root.AddSlot("Status");
        _statusRow.AttachComponent<RectTransform>();
        BrowserParts.Height(_statusRow, StatusHeight);
        var statusLayout = _statusRow.AttachComponent<HorizontalLayout>();
        statusLayout.Spacing.Value = 6f;
        statusLayout.StretchWidth.Value = false;
        statusLayout.StretchHeight.Value = true;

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
        _favourites = new InventoryFavourites(_parts, OnUi, () => { RepaintCards(); RebuildBar(); });
        RebuildBar();
        RefreshGroups();
        Reload();
    }

    private void BuildViewport(Slot body)
    {
        var host = body.AddSlot("Grid");
        host.AttachComponent<RectTransform>();
        var hostElement = host.AttachComponent<LayoutElement>();
        hostElement.FlexibleWidth.Value = 1f;
        hostElement.FlexibleHeight.Value = 1f;

        var viewport = host.AddSlot("Viewport");
        _viewportRect = viewport.AttachComponent<RectTransform>();
        _viewportRect.AnchorMin.Value = float2.Zero;
        _viewportRect.AnchorMax.Value = float2.One;
        _viewportRect.OffsetMin.Value = float2.Zero;
        _viewportRect.OffsetMax.Value = new float2(-(DashScrollbar.Width + 8f), 0f);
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

        _scrollbar = DashScrollbar.OnRightEdge(host, 0f, 0f, 0f);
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

    private void RebuildBar()
    {
        var bar = _bar;
        if (bar == null || bar.IsDestroyed)
            return;
        bar.DestroyChildren();
        _dropRects.Clear();
        var nav = BarStrip(bar, "Nav");
        var tools = BarStrip(bar, "Tools");
        _barNav = nav.GetComponent<RectTransform>();
        _barTools = tools.GetComponent<RectTransform>();
        FillBar(nav, tools);
        _barNavMin = StripWidth(nav, preferred: false);
        _barToolsMin = StripWidth(tools, preferred: false);
        _barToolsPref = StripWidth(tools, preferred: true);
        FitBar();
        RebuildStatusRow();
        MarkDirty();
    }

    private void FillBar(Slot nav, Slot tools)
    {
        bool signedIn = _source.SignedIn;
        bool carrying = _carried.HasValue;
        bool canUp = _chain.Count > 1;
        bool canChange = CanEditHere;
        var up = AddBarButton(nav, InventoryScreenLocale.Up, canUp ? TabFill : ControlFill, 56f, GoUp);
        if (canUp)
            _dropRects.Add((up.GetComponent<RectTransform>()!, _chain[_chain.Count - 2]));

        var here = nav.AddSlot("Here");
        here.AttachComponent<RectTransform>();
        var hereElement = here.AttachComponent<LayoutElement>();
        hereElement.MinWidth.Value = HereMinWidth;
        hereElement.FlexibleWidth.Value = 1f;
        var hereText = _parts.Label(here, BrowserParts.Truncate(FolderName, 40), DashTheme.FontBody, HereInk(), BrowserParts.Weight.Semibold);
        hereText.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        AddPlaceChip(nav);

        if (!signedIn)
            return;

        if (carrying)
        {
            var carried = _carried!.Value;
            var hint = tools.AddSlot("Hint");
            hint.AttachComponent<RectTransform>();
            var hintElement = BrowserParts.Size(hint, 400f, BarHeight);
            hintElement.MinWidth.Value = 120f;
            hintElement.FlexibleWidth.Value = 1f;
            var hintText = _parts.Label(hint, InventoryScreenLocale.Moving(BrowserParts.Truncate(carried.Name, 22)).Resolve(),
                DashTheme.FontSmall, DashTheme.TextDim, BrowserParts.Weight.Regular);
            hintText.HorizontalAlignment.Value = TextHorizontalAlignment.Right;
            AddBarButton(tools, InventoryScreenLocale.Cancel, TabFill, 84f, CancelCarry);
            return;
        }

        if (_mergeOffer is { } offer)
        {
            AddMergeOffer(tools, offer.Folder, offer.Target);
            return;
        }

        // right group follows the selection, nothing selected = the two world save buttons, else actions for the selection
        var selected = SelectedEntry();
        if (selected.HasValue)
        {
            var entry = selected.Value;
            AddEntryActions(tools, entry, canChange);
            _favourites?.AddButtons(tools, entry, AddBarButton, (text, tint) => SetStatus(text, tint));
        }
        else if (_search.Length == 0)
        {
            AddBarButton(tools, canChange ? InventoryScreenLocale.SaveHeld : InventoryScreenLocale.SaveHeldToMine, TabFill, canChange ? 96f : 150f, SaveHeld);
            AddBarButton(tools, canChange ? InventoryScreenLocale.SaveAvatar : InventoryScreenLocale.SaveAvatarToMine, TabFill, canChange ? 108f : 162f, SaveAvatar);
            // the library is no root of the side tree, so its delete requests are reached from in here
            if (Here.IsLibrary && RankIn(Inventory.LibraryId) <= 2 && _requestCounts.TryGetValue(Inventory.LibraryId, out int asked) && asked > 0)
                AddBarButton(tools, InventoryLibraryLocale.Requests(asked).Resolve(), ControlFill, 160f, () => OpenRequests(Inventory.LibraryId, LibraryName));
        }

        BuildSearchWell(tools);
        AddBarButton(tools, SortLabel(_sort), TabFill, 80f, CycleSort);
        if (canChange)
            AddBarButton(tools, _pickForMove ? InventoryScreenLocale.Pick : InventoryScreenLocale.Move, _pickForMove ? AccentColor : TabFill, 66f, StartMove);
    }

    // change where allowed, share where allowed, remove a shared thing from this inventory, and open/spawn/wear/orb anywhere
    private void AddEntryActions(Slot tools, in InventoryEntry selected, bool canChange)
    {
        var entry = selected;
        bool reachable = entry.LinkAccess != InventoryAccess.None;
        if (entry.IsLibrary)
        {
            AddBarButton(tools, InventoryScreenLocale.Open, AccentColor, 76f, () => NavigateInto(entry));
            return;
        }
        if (entry.IsLink)
        {
            // anything shared in can be taken out, that is this account's no to it and nobody else's
            AddBarButton(tools, _confirmDeleteLeft > 0f ? InventoryScreenLocale.Confirm : InventoryScreenLocale.Remove,
                _confirmDeleteLeft > 0f ? DashTheme.Negative : TabFill, 84f, DeleteSelected);
            if (entry.IsKeptLink)
                AddBarButton(tools, InventoryScreenLocale.Rename, TabFill, 80f, () => OpenDialog(DialogKind.Rename));
            if (reachable)
                AddBarButton(tools, InventoryScreenLocale.CopyLink, TabFill, 96f, () => CopyLink(entry));
        }
        else
        {
            if (canChange)
                AddBarButton(tools, InventoryScreenLocale.Rename, TabFill, 80f, () => OpenDialog(DialogKind.Rename));
            AddDeleteAction(tools, entry);
            if (_canShare)
            {
                AddBarButton(tools, entry.IsShared ? InventoryScreenLocale.Sharing : InventoryScreenLocale.Share, entry.IsShared ? ShareFill : TabFill, 84f, () => OpenShare(entry));
                if (entry.IsShared)
                    AddBarButton(tools, InventoryScreenLocale.SpawnLink, TabFill, 104f, () => SpawnLinkCard(entry));
            }
        }
        if (!reachable)
            return;
        // the group's own say, its file never came with the row
        if (entry.Locked && entry.Kind != InventoryEntryKind.Folder)
        {
            AddBarButton(tools, InventoryScreenLocale.RoleLocked, ControlFill, 150f, () => RefuseLocked(entry));
            return;
        }
        switch (entry.Kind)
        {
            case InventoryEntryKind.Folder:
                AddBarButton(tools, InventoryScreenLocale.Open, AccentColor, 76f, () => NavigateInto(entry));
                break;
            case InventoryEntryKind.Item:
                if (entry.IsAvatar)
                    AddBarButton(tools, InventoryScreenLocale.Equip, TabFill, 70f, () => EquipItem(entry));
                AddBarButton(tools, InventoryScreenLocale.Spawn, AccentColor, 76f, () => SpawnItem(entry));
                break;
            case InventoryEntryKind.World:
                if (!entry.IsLink && _access.CanChange())
                    AddBarButton(tools, WorldsPublishLabel, TabFill, 84f, () => PublishWorld(entry));
                AddBarButton(tools, InventoryScreenLocale.Orb, TabFill, 60f, () => SpawnWorldOrb(entry));
                AddBarButton(tools, InventoryScreenLocale.Open, AccentColor, 76f, () => OpenWorld(entry));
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
                AddBarButton(tools, mine ? InventoryScreenLocale.TakeBackRequest : InventoryScreenLocale.DeleteAsked, mine ? TabFill : ControlFill, mine ? 150f : 116f,
                    mine ? () => WithdrawRequest(entry, asked) : (Action)(() => SetStatus(InventoryScreenLocale.DeleteAskedBy(asked.ByName).Resolve(), DashTheme.TextDim)));
                return;
            }
            AddBarButton(tools, confirming ? InventoryScreenLocale.Confirm : InventoryScreenLocale.AskToDelete, confirming ? DashTheme.Warning : TabFill, confirming ? 84f : 120f,
                DeleteSelected);
            return;
        }
        if (!_access.CanChange())
            return;
        AddBarButton(tools, confirming ? InventoryScreenLocale.Confirm : InventoryScreenLocale.Delete, confirming ? DashTheme.Negative : TabFill, 76f, DeleteSelected);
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

    private Slot AddBarButton(Slot row, in LocaleText label, color fill, float width, Action onClick)
        => BindLabel(AddBarButton(row, label.Resolve(), fill, width, onClick), in label);

    // the label follows a language switch while the button is up
    private static Slot BindLabel(Slot cell, in LocaleText label)
    {
        LocaleTextRegistry.Bind(cell.FindChild("Label", recursive: false)?.GetComponent<Text>(), in label);
        return cell;
    }

    private Slot AddBarButton(Slot row, string label, color fill, float width, Action onClick)
    {
        var cell = AddInlineButton(row, label, fill, width, onClick);
        var element = cell.GetComponent<LayoutElement>()!;
        element.MinWidth.Value = width;
        element.MinHeight.Value = BarHeight;
        element.PreferredHeight.Value = BarHeight;
        var textRect = cell.FindChild("Label", recursive: false)!.GetComponent<RectTransform>()!;
        SettingsUI.SetOffsets(textRect, new float2(ControlTextInset, 0f), new float2(-ControlTextInset, 0f));
        return cell;
    }

    private static Slot BarStrip(Slot bar, string name)
    {
        var strip = bar.AddSlot(name);
        strip.AttachComponent<RectTransform>();
        if (name == "Tools")
        {
            var flow = strip.AttachComponent<WrapLayout>();
            flow.Spacing.Value = BarGap;
            flow.LineSpacing.Value = BarGap;
            return strip;
        }
        var layout = strip.AttachComponent<HorizontalLayout>();
        layout.Spacing.Value = BarGap;
        layout.StretchWidth.Value = false;
        layout.StretchHeight.Value = true;
        return strip;
    }

    private static float StripWidth(Slot strip, bool preferred)
    {
        float sum = 0f;
        int count = 0;
        foreach (var child in strip.Children)
        {
            var element = child.GetComponent<LayoutElement>();
            if (element == null)
                continue;
            sum += preferred ? MathF.Max(element.MinWidth.Value, element.PreferredWidth.Value) : element.MinWidth.Value;
            count++;
        }
        return count > 1 ? sum + BarGap * (count - 1) : sum;
    }

    // selection adds rename/delete/equip/spawn, so that strip wraps below the folder when needed, not clipped off a narrow window
    private void FitBar()
    {
        var bar = _bar;
        if (bar == null || bar.IsDestroyed || _barNav == null || _barTools == null)
            return;
        float width = bar.GetComponent<RectTransform>()?.ArrangedRect.width ?? 0f;
        if (width <= 0f)
            return;
        bool hasTools = _barToolsMin > 0f;
        bool inline = !hasTools || width >= _barNavMin + BarGap + _barToolsPref;
        int toolRows = 1;
        float used = 0f;
        if (!inline)
        {
            foreach (var child in _barTools.Slot.Children)
            {
                if (!child.ActiveSelf.Value || child.GetComponent<LayoutElement>() is not { } element)
                    continue;
                float childWidth = MathF.Min(width, MathF.Max(element.MinWidth.Value, element.PreferredWidth.Value));
                if (used > 0f && used + BarGap + childWidth > width)
                {
                    toolRows++;
                    used = 0f;
                }
                used += (used > 0f ? BarGap : 0f) + childWidth;
            }
        }
        int rows = inline ? 1 : toolRows + 1;
        if (rows != _barRows)
        {
            _barRows = rows;
            BrowserParts.Height(bar, BarHeight * rows + BarGap * (rows - 1));
        }
        if (rows == 1)
        {
            float toolsWidth = hasTools ? MathF.Min(_barToolsPref, width - _barNavMin - BarGap) : 0f;
            SettingsUI.SetAnchors(_barNav, float2.Zero, float2.One);
            SettingsUI.SetOffsets(_barNav, float2.Zero, new float2(-(hasTools ? toolsWidth + BarGap : 0f), 0f));
            SettingsUI.SetAnchors(_barTools, new float2(1f, 0f), float2.One);
            SettingsUI.SetOffsets(_barTools, new float2(-toolsWidth, 0f), float2.Zero);
        }
        else
        {
            SettingsUI.SetAnchors(_barNav, new float2(0f, 1f), float2.One);
            SettingsUI.SetOffsets(_barNav, new float2(0f, -BarHeight), float2.Zero);
            SettingsUI.SetAnchors(_barTools, float2.Zero, new float2(1f, 0f));
            SettingsUI.SetOffsets(_barTools, float2.Zero, new float2(0f, BarHeight * toolRows + BarGap * (toolRows - 1)));
        }
    }

    private void BuildSearchWell(Slot bar)
    {
        var cell = bar.AddSlot("SearchWell");
        _searchCell = cell;
        cell.AttachComponent<RectTransform>();
        var element = cell.AttachComponent<LayoutElement>();
        element.MinWidth.Value = 120f;
        element.PreferredWidth.Value = 180f;
        element.FlexibleWidth.Value = 1f;
        element.FlexibleHeight.Value = 1f;
        element.MinHeight.Value = BarHeight;
        element.PreferredHeight.Value = BarHeight;
        ApplyRoundedPanel(cell, ControlFill, _focus == Field.Search ? AccentColor : RowBorder);
        var button = cell.AttachComponent<Button>();
        button.Clicked += (_, _) => { _focus = _focus == Field.Search ? Field.None : Field.Search; RebuildBar(); };
        bool empty = _search.Length == 0;
        _parts.Label(cell, empty ? (_focus == Field.Search ? InventoryScreenLocale.TypeToSearch : InventoryScreenLocale.Search).Resolve() : _search,
            DashTheme.FontBody, empty ? TextDim : TextPrimary, BrowserParts.Weight.Regular,
            TextHorizontalAlignment.Left, padLeft: ControlTextInset, padRight: ControlTextInset);
    }

    // left = last message, selection info or listing. right = upload progress for saves made here, then the pages
    private void RebuildStatusRow()
    {
        var row = _statusRow;
        if (row == null || row.IsDestroyed)
            return;
        row.DestroyChildren();

        var selected = SelectedEntry();
        string? offer = _mergeOffer is { } pending ? InventoryFolderLocale.MergeOffer(pending.Folder.Name, pending.Target.Name).Resolve() : null;
        string? broken = _notice == null && offer == null && !_loading && selected is { IsBroken: true } lost ? DescribeBroken(lost) : null;
        string text = _notice ?? offer ?? broken ?? (_loading ? InventoryScreenLocale.Loading.Resolve() : selected.HasValue ? DescribeEntry(selected.Value) : DescribeListing());
        var tint = _notice != null ? _noticeColor
            : offer != null || broken != null || (PlaceWarns() && !selected.HasValue) ? DashTheme.Warning : DashTheme.TextDim;
        _notice = null;

        var textSlot = row.AddSlot("Text");
        textSlot.AttachComponent<RectTransform>();
        textSlot.AttachComponent<LayoutElement>().FlexibleWidth.Value = 1f;
        _status = _parts.Label(textSlot, text, DashTheme.FontSmall, tint, BrowserParts.Weight.Regular);
        _status.HorizontalAlignment.Value = TextHorizontalAlignment.Left;

        _syncLine = null;
        if (_source.SyncStatus.HasValue)
        {
            var syncSlot = row.AddSlot("Sync");
            syncSlot.AttachComponent<RectTransform>();
            BrowserParts.Size(syncSlot, SyncWidth, StatusHeight);
            _syncLine = _parts.Label(syncSlot, string.Empty, DashTheme.FontSmall, DashTheme.TextDim, BrowserParts.Weight.Regular);
            _syncLine.HorizontalAlignment.Value = TextHorizontalAlignment.Right;
            ShowSyncState();
        }

        int pages = PageCount();
        if (pages <= 1)
            return;
        AddInlineButton(row, "‹", _page > 0 ? TabFill : ControlFill, 40f, PrevPage);
        var pageSlot = row.AddSlot("Page");
        pageSlot.AttachComponent<RectTransform>();
        BrowserParts.Size(pageSlot, 72f, StatusHeight);
        _parts.Label(pageSlot, $"{_page + 1} / {pages}", DashTheme.FontSmall, DashTheme.TextDim, BrowserParts.Weight.Regular);
        AddInlineButton(row, "›", _page < pages - 1 ? TabFill : ControlFill, 40f, NextPage);
    }

    private void ShowSyncState()
    {
        if (_syncLine == null || _syncLine.IsDestroyed)
            return;
        var state = _source.SyncStatus;
        BrowserParts.SetText(_syncLine, state.HasValue ? BrowserParts.Truncate(InventorySync.Describe(state.Value), SyncChars) : string.Empty);
        BrowserParts.SetColor(_syncLine.Color, state is { IsProblem: true } ? DashTheme.Warning : DashTheme.TextDim);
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
        if (_status != null && !_status.IsDestroyed)
        {
            BrowserParts.SetText(_status, text);
            BrowserParts.SetColor(_status.Color, tint);
        }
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
            facts.Add(InventoryScreenLocale.DescribeItem(entry.Name, kind, entry.ModifiedUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm"),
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
            return InventoryScreenLocale.SignedOut.Resolve();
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
        RebuildStatusRow();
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

    // hairline as its own row in the column, not pinned inside the row above
    // a pinned child resolves against the parents AUTHORED rect and a layout driven parent has the bloody
    // RectTransform default -xlinka
    private static void Rule(Slot column, in color tint)
    {
        var rule = column.AddSlot("Rule");
        rule.AttachComponent<RectTransform>();
        BrowserParts.Height(rule, 1f);
        rule.AttachComponent<Image>().Tint.Value = tint;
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
        FitBar();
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

    private void AddMergeOffer(Slot tools, in InventoryEntry folder, in InventoryPlace target)
    {
        var hint = tools.AddSlot("Hint");
        hint.AttachComponent<RectTransform>();
        var hintElement = BrowserParts.Size(hint, 400f, BarHeight);
        hintElement.MinWidth.Value = 120f;
        hintElement.FlexibleWidth.Value = 1f;
        var hintText = _parts.Label(hint, InventoryFolderLocale.MergeQuestion(BrowserParts.Truncate(folder.Name, 22), BrowserParts.Truncate(target.Name, 22)).Resolve(),
            DashTheme.FontSmall, DashTheme.TextDim, BrowserParts.Weight.Regular);
        hintText.HorizontalAlignment.Value = TextHorizontalAlignment.Right;
        string cancel = InventoryFolderLocale.Cancel.Resolve();
        string merge = InventoryFolderLocale.MergeButton.Resolve();
        AddBarButton(tools, cancel, TabFill, LabelWidth(cancel), CancelMerge);
        AddBarButton(tools, merge, AccentColor, LabelWidth(merge), ConfirmMerge);
    }

    // wide enough for a word in any UI language
    private static float LabelWidth(string label) => MathF.Max(84f, 2f * ControlTextInset + 10f * label.Length);

    // merges both folders into the existing one, then re-reads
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

    // once equipped the avatar's own arrival shows in the world, so the readout only covers the fetch
    private void EquipItem(InventoryEntry entry) => FetchWithReadout(entry, SpawnLocale.PuttingOn, (world, path, readout) =>
    {
        var manager = world.LocalUser?.Root?.GetRegisteredComponent<Lumora.Core.Components.Avatar.AvatarEquipManager>();
        if (manager == null)
        {
            Refuse(InventoryScreenLocale.NothingToWear, readout);
            return;
        }
        // equip isnt spawn, where props are refused the avatar still loads straight onto the user
        if (!CanSpawnHere(world, out _))
        {
            Await(Task.Run(() => Inventory.ReadItem(path)), tree =>
            {
                if (tree == null || world.IsDestroyed || manager.IsDestroyed)
                {
                    Refuse(InventoryScreenLocale.CouldNotLoad(entry.Name), readout);
                    return;
                }
                world.RunSynchronously(() =>
                {
                    var loading = !world.IsDestroyed && !manager.IsDestroyed
                        ? manager.LoadToWear(tree, entry.Name, loaded =>
                        {
                            if (loaded != null && !manager.IsDestroyed && manager.EquipAvatar(loaded, replaceCurrent: true))
                            {
                                ModelImportIndicator.Hide(readout, SpawnLocale.Wearing, SpawnLocale.PutOn);
                                TellLater(InventoryScreenLocale.Wearing(entry.Name).Resolve(), DashTheme.TextDim);
                                return;
                            }
                            if (loaded != null && !loaded.IsDestroyed)
                                loaded.Destroy();
                            RefuseLater(InventoryScreenLocale.WouldNotGoOn(entry.Name), readout);
                        })
                        : null;
                    if (loading == null)
                        RefuseLater(InventoryScreenLocale.CouldNotLoad(entry.Name), readout);
                });
            }, why => ModelImportIndicator.Fail(LocaleText.Plain(why), readout));
            return;
        }
        LoadFetched(world, path, entry.Name, readout, spawned => spawned.GlobalPosition = SpawnPosition(world), spawned =>
        {
            spawned.GlobalPosition = SpawnPosition(world);
            if (!manager.IsDestroyed && manager.EquipAvatar(spawned, replaceCurrent: true))
            {
                ModelImportIndicator.Hide(readout, SpawnLocale.Wearing, SpawnLocale.PutOn);
                TellLater(InventoryScreenLocale.Wearing(entry.Name).Resolve(), DashTheme.TextDim);
            }
            else
            {
                InspectorUndo.Record(world, SlotExistenceUndoBatch.Created(world, new[] { spawned }, UndoLocale.SpawnItem));
                ModelImportIndicator.Follow(readout, spawned, SpawnLocale.WouldNotEquip, SpawnLocale.Spawned);
                TellLater(InventoryScreenLocale.WouldNotEquip(entry.Name).Resolve(), DashTheme.TextDim);
            }
        });
    });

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
        _busy = true;
        SetStatus(InventoryScreenLocale.SavingAvatar.Resolve(), DashTheme.TextDim);
        var place = SaveHere(out var notice);
        Await(SaveInWorld(world, () => _source.SaveItem(avatar, avatar.Name, place)), result =>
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
        BrowserParts.Panel(well, DashTheme.Field, DashTheme.RadiusControl, DashTheme.Accent, 1.5f);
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
        BindLabel(AddInlineButton(buttons, InventoryScreenLocale.Cancel.Resolve(), TabFill, 84f, CloseDialog), InventoryScreenLocale.Cancel);
        BindLabel(AddInlineButton(buttons, InventoryScreenLocale.Ok.Resolve(), AccentColor, 84f, ConfirmDialog), InventoryScreenLocale.Ok);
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
