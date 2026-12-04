// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Files;
using Lumora.Core.Components.Import;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Core.Files;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// NOTHING ON THIS SCREEN TOUCHES THE DISK ON THE MAIN THREAD. Exists, a size, a parent folder, any of it can hang for
// a fucking minute on a dead share
// listings, drive checks and new folders run on their own threads and land in the update
// userspace only, a path here never reaches a synced field or another machine
[ComponentCategory("Hidden")]
[UserspaceOnly]
public sealed class FileBrowserScreen : DashboardScreen, IDashboardKeyInput
{
    private const int MaxColumns = 8;
    private const float MinCardWidth = 96f;
    // toolbar = two strips, nav = Up + path and actions = search + tools
    // side by side while the path keeps PathMinWidth, stacked below that
    private const float ToolbarRow = 40f;
    private const float ToolbarGap = 6f;
    private const float UpWidth = 56f;
    private const float DrivesWidth = 76f;
    private const float PathMinWidth = 240f;
    private const float SearchWidth = 180f;
    private const float RefreshWidth = 84f;
    private const float FolderWidth = 96f;
    private const float OpenWidth = 110f;
    private const float RawWidth = 104f;
    private const float SaveHereWidth = 96f;
    private const float ToolsWidth = SearchWidth + RefreshWidth + FolderWidth + OpenWidth + RawWidth + ToolbarGap * 4f;
    // square-ish tile, art on top as folder shape or type badge, name under it
    private const float CardHeight = 112f;
    private const float TileArtHeight = 62f;
    private const float CardSpacing = 6f;
    private const float ContentPad = 6f;
    // extra rows above/below the viewport so a fast scroll doesn't flash a blank row before recycle catches up
    // higher = smoother but more live draw surfaces -xlinka
    private const int BufferRows = 2;

    private const float RailWidth = 196f;
    private const float RailRowHeight = 46f;
    // below this window width the drives go behind a button and the places grid
    private const float RailMinWindow = 620f;
    private const double PlacesEverySeconds = 10.0;
    private const double HeldCheckEverySeconds = 0.4;
    private const double WaitShowsAfter = 0.3;
    private const string LastFolderKey = "Files.LastFolder";

    // type tints are translucent washes over the viewport, so the folder tint keeps its alpha. opaque amber turns a
    // folder card into a road sign -xlinka
    private static readonly color FolderColor =
        new color(DashTheme.Warning.r, DashTheme.Warning.g, DashTheme.Warning.b, 0.40f);
    private static readonly color FileColor = DashTheme.Surface;
    private static readonly color RowBorder = DashTheme.Outline;
    private static readonly color ViewportFill = DashTheme.Field;
    private static readonly color BarFill = DashTheme.Surface;
    private static readonly color ToolFill = DashTheme.Surface;
    private static readonly color TextPrimary = DashTheme.Text;
    private static readonly color TextDim = DashTheme.TextDim;
    private static readonly color ScrollHandleColor = DashTheme.Accent;

    private const float LaidOutViewportFloor = 100f;

    private const double DoublePressSeconds = 0.45;

    private static readonly LocaleText PressHint = "Files.Browser.Hint".AsLocale("Press to select. Press twice to open a folder or import a file.");
    private static readonly LocaleText UpLabel = "Files.Browser.Up".AsLocale("Up");
    private static readonly LocaleText DrivesLabel = "Files.Browser.Drives".AsLocale("Drives");
    private static readonly LocaleText RefreshLabel = "Files.Browser.Refresh".AsLocale("Refresh");
    private static readonly LocaleText NewFolderLabel = "Files.Browser.NewFolder".AsLocale("+ Folder");
    private static readonly LocaleText OpenFolderLabel = "Files.Browser.OpenFolder".AsLocale("Open folder");
    private static readonly LocaleText RawLabel = "Files.Browser.Raw".AsLocale("As raw file");
    private static readonly LocaleText SaveHereLabel = "Files.Browser.SaveHere".AsLocale("Save here");
    private static readonly LocaleText SearchHint = "Files.Browser.Search".AsLocale("Type to search");
    private static readonly LocaleText PathHint = "Files.Browser.PathHint".AsLocale("Type or paste a folder path");
    private static readonly LocaleText FoldersHeading = "Files.Browser.Folders".AsLocale("FOLDERS");
    private static readonly LocaleText DrivesHeading = "Files.Browser.DrivesHeading".AsLocale("DRIVES");
    private static readonly LocaleText Waiting = "Files.Browser.Waiting".AsLocale("Waiting for {0}  ·  {1} s");
    private static readonly LocaleText Silent = "Files.Browser.Silent".AsLocale("{0} didn't answer. It may be offline.");
    private static readonly LocaleText Stopped = "Files.Browser.Stopped".AsLocale("{0} stopped answering. Showing the {1} items that came through.");
    private static readonly LocaleText NotThere = "Files.Browser.NotThere".AsLocale("{0} isn't there.");
    private static readonly LocaleText NoAccess = "Files.Browser.NoAccess".AsLocale("You don't have permission to open {0}.");
    private static readonly LocaleText Offline = "Files.Browser.Offline".AsLocale("{0} is unavailable: the drive or server isn't answering.");
    private static readonly LocaleText CantOpen = "Files.Browser.CantOpen".AsLocale("Couldn't open {0}: {1}");
    private static readonly LocaleText SoFar = "Files.Browser.SoFar".AsLocale("{0} items so far…");
    private static readonly LocaleText Capped = "Files.Browser.Capped".AsLocale("Showing the first {0} items. Search or use a smaller folder for the rest.");
    private static readonly LocaleText Empty = "Files.Browser.Empty".AsLocale("This folder is empty.");
    private static readonly LocaleText NoShares = "Files.Browser.NoShares".AsLocale("This server lists no shares. Type one anyway, like {0}\\share.");
    private static readonly LocaleText LastGone = "Files.Browser.LastGone".AsLocale("Your last folder isn't available, so this is Documents.");
    private static readonly LocaleText FolderPressAgain = "Files.Browser.FolderPressAgain".AsLocale("{0}  ·  folder, press it again to open it");
    private static readonly LocaleText DriveFacts = "Files.Browser.DriveFacts".AsLocale("{0}  ·  {1} free of {2}");
    private static readonly LocaleText DriveUnavailable = "Files.Browser.DriveUnavailable".AsLocale("{0}  ·  unavailable");
    private static readonly LocaleText Unavailable = "Files.Browser.Unavailable".AsLocale("Unavailable");
    private static readonly LocaleText Checking = "Files.Browser.Checking".AsLocale("Checking…");
    private static readonly LocaleText FreeLine = "Files.Browser.Free".AsLocale("{0} free");
    private static readonly LocaleText PickFirst = "Files.Browser.PickFirst".AsLocale("Select a file first.");
    private static readonly LocaleText PickDrive = "Files.Browser.PickDrive".AsLocale("Open a drive or folder first.");
    private static readonly LocaleText HoldingFile = "Files.Browser.Holding".AsLocale("You're holding {0}. Save here puts a copy in this folder.");
    private static readonly LocaleText NewFolderTitle = "Files.Browser.NewFolderTitle".AsLocale("Create new folder");
    private static readonly LocaleText NewFolderHint = "Files.Browser.NewFolderHint".AsLocale("Folder name…");
    private static readonly LocaleText NewFolderCancel = "Files.Browser.Cancel".AsLocale("Cancel");
    private static readonly LocaleText NewFolderCreate = "Files.Browser.Create".AsLocale("Create");
    private static readonly LocaleText NameEmpty = "Files.Browser.NameEmpty".AsLocale("Name cannot be empty.");
    private static readonly LocaleText NameLong = "Files.Browser.NameLong".AsLocale("That name is too long.");
    private static readonly LocaleText NameBad = "Files.Browser.NameBad".AsLocale("Name has invalid characters.");
    private static readonly LocaleText NameTaken = "Files.Browser.NameTaken".AsLocale("Folder already exists.");
    private static readonly LocaleText AccessRefused = "Files.Browser.AccessRefused".AsLocale("Your phone hides its pictures, videos and music here until you allow Lumora to see them.");
    private static readonly LocaleText AccessBlocked = "Files.Browser.AccessBlocked".AsLocale("Android won't ask again. Allow Lumora's photos, videos and music access in your phone's settings, under Apps.");
    private static readonly LocaleText AccessAllow = "Files.Browser.AccessAllow".AsLocale("Allow access");
    private static readonly LocaleText AccessSettings = "Files.Browser.AccessSettings".AsLocale("Open settings");

    // a phone hides the files in its shared storage until the person allows it. the question goes up when a folder
    // there opens, and a strip over the grid says when the answer was no, with the two ways to change it - xlinka
    private const float AccessHeight = 46f;
    private const float AccessChipWidth = 128f;
    private Slot? _accessStrip;
    private Text? _accessText;
    private bool _accessCovered;
    private StorageAccessState _accessState = StorageAccessState.Granted;

    private string _currentPath = string.Empty;
    private string? _selectedName;
    private string _search = string.Empty;
    private DateTime _lastPress;
    private string? _lastPressPath;
    private TextInput? _pathInput;
    private RoundedPanel? _pathPanel;
    private bool _pathSubmitted;
    private bool _pathWrong;
    private Text? _statusLabel;
    private Text? _searchLabel;
    private Text? _waitLabel;
    private Slot? _waitSlot;
    private Slot? _contentSlot;
    private RectTransform? _contentRect;
    private Dashboard? _dashboard;

    private ScrollRect? _scroll;
    private RectTransform? _viewportRect;
    private Slot? _scrollTrack;
    private RectTransform? _scrollHandle;
    private float _handlePressY;
    private float _handlePressScroll;
    private float _handleTarget;
    private bool _handleDragging;
    private int _scrollHandleRetries;

    private bool _newFolderActive;
    private bool _newFolderBusy;
    private bool _searchFocused;
    private BorderedImage? _searchWell;
    private string _newFolderName = string.Empty;
    private Slot? _newFolderSlot;
    private Text? _newFolderNameText;
    private Text? _newFolderErrorText;
    private readonly List<Entry> _entries = new();
    private readonly List<Entry> _filtered = new();

    private readonly List<CardView> _pool = new();
    private int _boundFirstRow = -1;
    private float _lastCardW = -1f;
    private int _columns = MaxColumns;
    private RectTransform? _toolbarRect;
    private LayoutElement? _toolbarElement;
    private RectTransform? _navRect;
    private RectTransform? _toolsRect;
    private int _toolbarRows;
    private IAssetProvider<FontSet>? _font;
    private RoundedRectTextureProvider? _rounded;

    private FolderListing? _pending;
    private string? _pendingSelect;
    private bool _pendingTyped;
    private bool _pendingCommitted;
    private bool _startingUp;
    private string? _landingNote;
    private readonly ConcurrentQueue<Action> _fromWorkers = new();

    private readonly List<FilePlace> _places = new();
    private bool _placesBusy;
    private double _placesAge = PlacesEverySeconds;
    private Slot? _rail;
    private Slot? _railContent;
    private ScrollRect? _railScroll;
    private string _railSignature = string.Empty;
    private Slot? _drivesButton;
    private bool? _railShown;

    private double _heldAge;
    private Slot? _saveHereButton;
    private CarriedFile? _heldFile;

    private readonly struct Entry
    {
        public readonly string Name;
        public readonly bool IsDirectory;
        public readonly long Size;
        public readonly FilePlace? Place;

        public Entry(string name, bool isDirectory, long size, FilePlace? place = null)
        {
            Name = name;
            IsDirectory = isDirectory;
            Size = size;
            Place = place;
        }

        public Entry(in FileRow row) : this(row.Name, row.IsDirectory, row.Size)
        {
        }
    }

    // pooled card. EntryIndex = filtered-list index shown, -1 = unbound/hidden
    // Path/IsDirectory/BaseColor are read back by the click handler and selection highlight -xlinka
    private sealed class CardView
    {
        public Slot Slot = null!;
        public RectTransform Rect = null!;
        public BorderedImage Bg = null!;
        public Text Label = null!;
        public Slot FolderArt = null!;
        public Slot BadgeSlot = null!;
        public RoundedPanel Badge = null!;
        public Text BadgeLabel = null!;
        public string Name = string.Empty;
        public string Path = string.Empty;
        public bool IsDirectory;
        public long Size;
        public FilePlace? Place;
        public color BaseColor;
        public int EntryIndex = -1;
        public bool Active;
    }

    public string CurrentPath => _currentPath;
    public bool IsWaiting => _pending != null;
    public string StatusText => _statusLabel?.Content.Value ?? string.Empty;
    public int ItemCount => _filtered.Count;
    public int BuiltCards => _pool.Count;
    public IReadOnlyList<FilePlace> Places => _places;

    protected override void BuildContent(UIBuilder builder)
    {
        if (!IsExecutionAllowed) return;
        _dashboard = FindDashboard();
        var font = _dashboard?.Font.Target;
        var rounded = _dashboard?.RoundedSprite;
        _font = font;
        _rounded = rounded;

        var root = builder.Current;
        var v = root.AttachComponent<VerticalLayout>();
        v.Spacing.Value = 8f;
        v.PaddingLeft.Value = 12f;
        v.PaddingRight.Value = 12f;
        v.PaddingTop.Value = 12f;
        v.PaddingBottom.Value = 12f;
        v.StretchWidth.Value = true;
        v.StretchHeight.Value = false;

        BuildToolbar(root, font, rounded);
        BuildAccessStrip(root, font);
        BuildViewport(root, font, rounded);
        BuildStatusLine(root, font);
        BuildNewFolderModal(root, font, rounded);

        RefreshPlaces();

        // a remembered folder on an offline drive waits out its timeout like any press, then falls back to Documents
        // with a message
        // opening the screen never hangs
        var last = Settings.ReadValue(LastFolderKey, string.Empty);
        _startingUp = !string.IsNullOrEmpty(last);
        GoTo(_startingUp ? last : Documents(), serverOnly: false);
    }

    private static string Documents()
    {
        try { return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments); }
        catch (PlatformNotSupportedException) { return string.Empty; }
    }

    private Dashboard? FindDashboard() => Dashboard.Of(Slot);

    private void BuildToolbar(Slot root, IAssetProvider<FontSet>? font, RoundedRectTextureProvider? rounded)
    {
        var toolbar = root.AddSlot("Toolbar");
        _toolbarRect = toolbar.AttachComponent<RectTransform>();
        _toolbarElement = toolbar.AttachComponent<LayoutElement>();
        _toolbarRows = 0;

        var nav = ToolbarStrip(toolbar, "Nav");
        _navRect = nav.GetComponent<RectTransform>();
        AddToolButton(nav, UpLabel, GoUp, font, rounded, UpWidth);
        _drivesButton = AddToolButton(nav, DrivesLabel, ShowComputer, font, rounded, DrivesWidth);

        var pathSlot = nav.AddSlot("Path");
        pathSlot.AttachComponent<RectTransform>();
        var pathLE = pathSlot.AttachComponent<LayoutElement>();
        pathLE.FlexibleWidth.Value = 1f;
        pathLE.MinHeight.Value = 40f;
        pathLE.PreferredHeight.Value = 40f;
        _pathInput = DashTextField.Attach(pathSlot, font, 13f, PathHint.Resolve(), 1024);
        _pathPanel = pathSlot.GetComponent<RoundedPanel>();
        _pathInput.EditingStarted += _ =>
        {
            _pathSubmitted = false;
            SetSearchFocus(false);
            _pathInput?.SelectRange(0, _pathInput.Text.Value?.Length ?? 0);
        };
        _pathInput.EditingFinished += (_, typed) => SubmitPath(typed);
        // FocusLost fires first on Enter too, cheers, so restore waits a frame to see if a submit followed
        _pathInput.FocusLost += (_, _) => RunInUpdates(1, RestorePathIfAbandoned);

        // typing anywhere on this screen goes to search, no focus press needed. its press is for the VR keyboard
        var tools = ToolbarStrip(toolbar, "Tools");
        _toolsRect = tools.GetComponent<RectTransform>();
        var well = tools.AddSlot("Search");
        well.AttachComponent<RectTransform>();
        var wellLE = well.AttachComponent<LayoutElement>();
        wellLE.MinWidth.Value = 90f;
        wellLE.PreferredWidth.Value = SearchWidth;
        wellLE.FlexibleWidth.Value = 1f;
        wellLE.MinHeight.Value = 40f;
        wellLE.PreferredHeight.Value = 40f;
        var wellBg = well.AttachComponent<BorderedImage>();
        ApplyRounded(wellBg, DashTheme.Field, RowBorder, rounded);
        _searchWell = wellBg;
        well.AttachComponent<Button>().Clicked += (_, _) => SetSearchFocus(!_searchFocused);
        var wb = new UIBuilder(well);
        wb.Font(font).FontSize(13f);
        _searchLabel = wb.Text(SearchHint, 13f, TextDim);
        _searchLabel.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        _searchLabel.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        _searchLabel.WordWrap.Value = false;
        _searchLabel.Ellipsis.Value = true;
        FillRect(_searchLabel.RectTransform!, 14f, 14f, 0f, 0f);

        AddToolButton(tools, RefreshLabel, Refresh, font, rounded, RefreshWidth);
        AddToolButton(tools, NewFolderLabel, OpenNewFolderDialog, font, rounded, FolderWidth);
        AddToolButton(tools, OpenFolderLabel, OpenFolderHere, font, rounded, OpenWidth);
        AddToolButton(tools, RawLabel, ImportSelectedRaw, font, rounded, RawWidth);
        _saveHereButton = AddToolButton(tools, SaveHereLabel, SaveHeldHere, font, rounded, SaveHereWidth);
        _saveHereButton.ActiveSelf.Value = false;
        LayoutToolbar(1);
    }

    private static Slot ToolbarStrip(Slot toolbar, string name)
    {
        var strip = toolbar.AddSlot(name);
        strip.AttachComponent<RectTransform>();
        var h = strip.AttachComponent<HorizontalLayout>();
        h.Spacing.Value = ToolbarGap;
        h.StretchHeight.Value = true;
        h.StretchWidth.Value = false;
        return strip;
    }

    private void FitToolbar()
    {
        if (_toolbarRect == null)
            return;
        float width = _toolbarRect.ArrangedRect.width;
        if (width <= 0f)
            return;
        int rows = width >= UpWidth + ToolbarGap + PathMinWidth + ToolbarGap + ToolsWidth ? 1 : 2;
        if (rows != _toolbarRows)
            LayoutToolbar(rows);

        bool rail = width >= RailMinWindow;
        if (rail != _railShown)
        {
            _railShown = rail;
            if (_rail is { IsDestroyed: false })
                _rail.ActiveSelf.Value = rail;
            if (_drivesButton is { IsDestroyed: false })
                _drivesButton.ActiveSelf.Value = !rail;
        }
    }

    private void LayoutToolbar(int rows)
    {
        _toolbarRows = rows;
        float height = rows == 1 ? ToolbarRow : ToolbarRow * 2f + ToolbarGap;
        if (_toolbarElement != null)
        {
            _toolbarElement.MinHeight.Value = height;
            _toolbarElement.PreferredHeight.Value = height;
        }
        if (_navRect == null || _toolsRect == null)
            return;
        if (rows == 1)
        {
            SettingsUI.SetAnchors(_navRect, float2.Zero, float2.One);
            SettingsUI.SetOffsets(_navRect, float2.Zero, new float2(-(ToolsWidth + ToolbarGap), 0f));
            SettingsUI.SetAnchors(_toolsRect, new float2(1f, 0f), float2.One);
            SettingsUI.SetOffsets(_toolsRect, new float2(-ToolsWidth, 0f), float2.Zero);
        }
        else
        {
            SettingsUI.SetAnchors(_navRect, new float2(0f, 1f), float2.One);
            SettingsUI.SetOffsets(_navRect, new float2(0f, -ToolbarRow), float2.Zero);
            SettingsUI.SetAnchors(_toolsRect, float2.Zero, new float2(1f, 0f));
            SettingsUI.SetOffsets(_toolsRect, float2.Zero, new float2(0f, ToolbarRow));
        }
    }

    private void BuildAccessStrip(Slot root, IAssetProvider<FontSet>? font)
    {
        var strip = root.AddSlot("Access");
        strip.AttachComponent<RectTransform>();
        var le = strip.AttachComponent<LayoutElement>();
        le.MinHeight.Value = AccessHeight;
        le.PreferredHeight.Value = AccessHeight;
        SettingsUI.Panel(strip, DashTheme.Surface, DashTheme.Warning, DashTheme.RadiusCard);
        float chips = AccessChipWidth * 2f + ToolbarGap + 8f;
        _accessText = SettingsUI.Label(strip, "Text", font, DashTheme.FontSmall, TextPrimary, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(12f, 2f), new float2(-(chips + 8f), -2f));
        _accessText.WordWrap.Value = true;
        AccessChip(strip, "Allow", font, AccessAllow, ActionColour.Files, chips, () => StorageAccess.Current?.Ask());
        AccessChip(strip, "Settings", font, AccessSettings, ActionColour.Settings, AccessChipWidth + 8f,
            () => StorageAccess.Current?.OpenSettings());
        strip.ActiveSelf.Value = false;
        _accessStrip = strip;
    }

    private static void AccessChip(Slot strip, string name, IAssetProvider<FontSet>? font, LocaleText label, int colour,
        float right, Action press)
    {
        var host = SettingsUI.Child(strip, name, new float2(1f, 0.5f), new float2(1f, 0.5f),
            new float2(-right, -15f), new float2(-right + AccessChipWidth, 15f));
        var chip = SettingsChip.Build(host, font, DashTheme.FontSmall, DashTheme.RadiusControl);
        chip.Text.Content.Value = label.Resolve();
        ActionColour.PaintChip(chip, colour);
        chip.Button.Clicked += (_, _) => press();
    }

    // asked at the folder that needs it, once a run, a no leaves the strip up with the way to ask again
    private void AskForAccess(string path)
    {
        var access = StorageAccess.Current;
        if (access != null && access.State == StorageAccessState.NotAsked && access.Covers(path))
            access.Ask();
    }

    private void UpdateAccess()
    {
        var access = StorageAccess.Current;
        bool covered = access != null && _currentPath.Length > 0 && access.Covers(_currentPath);
        var state = covered ? access!.State : StorageAccessState.Granted;
        if (covered == _accessCovered && state == _accessState)
            return;
        // a yes, here or in the settings page, lists the folder again with what it was hiding
        bool allowed = covered && _accessCovered && state == StorageAccessState.Granted;
        _accessCovered = covered;
        _accessState = state;
        bool show = state is StorageAccessState.Refused or StorageAccessState.Blocked;
        if (_accessStrip is { IsDestroyed: false } && _accessStrip.ActiveSelf.Value != show)
            _accessStrip.ActiveSelf.Value = show;
        if (show && _accessText != null)
            _accessText.Content.Value = (state == StorageAccessState.Blocked ? AccessBlocked : AccessRefused).Resolve();
        if (allowed)
            Refresh();
    }

    private void BuildViewport(Slot root, IAssetProvider<FontSet>? font, RoundedRectTextureProvider? rounded)
    {
        // viewport + scrollbar side by side, handle drag sets the scroll directly
        // the grid is a wall of card buttons, drag-scrolling empty space or wheel only is unreliable -xlinka
        var area = root.AddSlot("ViewportArea");
        area.AttachComponent<RectTransform>();
        var areaLE = area.AttachComponent<LayoutElement>();
        areaLE.FlexibleHeight.Value = 1f;
        areaLE.MinHeight.Value = 200f;
        var areaLayout = area.AttachComponent<HorizontalLayout>();
        areaLayout.Spacing.Value = 6f;
        areaLayout.StretchWidth.Value = false;
        areaLayout.StretchHeight.Value = true;

        BuildRail(area, font);

        var viewport = area.AddSlot("Viewport");
        _viewportRect = viewport.AttachComponent<RectTransform>();
        var le = viewport.AttachComponent<LayoutElement>();
        le.FlexibleWidth.Value = 1f;
        le.FlexibleHeight.Value = 1f;

        var viewportBg = viewport.AttachComponent<BorderedImage>();
        ApplyRounded(viewportBg, ViewportFill, RowBorder, rounded);

        viewport.AttachComponent<Mask>();
        _scroll = viewport.AttachComponent<ScrollRect>();
        _scroll.ScrollSensitivity.Value = new float2(1f, 1f);
        // a second press opens or imports, act on release so a drag can't trigger either
        _scroll.RowsActOnRelease.Value = true;
        _scroll.ScrollChanged += (_, _) => OnScrollChanged();

        _contentSlot = viewport.AddSlot("Content");
        _contentRect = _contentSlot.AttachComponent<RectTransform>();
        _contentRect.AnchorMin.Value = new float2(0f, 1f);
        _contentRect.AnchorMax.Value = new float2(1f, 1f);
        _contentRect.OffsetMin.Value = new float2(0f, -CardHeight);
        _contentRect.OffsetMax.Value = new float2(0f, 0f);

        // no GridLayout on purpose, cards are virtualized, placed by index, RelayoutVirtual
        // an auto-layout walking every child every frame defeats the bloody point -xlinka

        _scroll.Content.Target = _contentRect;

        _waitSlot = SettingsUI.Child(viewport, "Wait", new float2(0.5f, 0.5f), new float2(0.5f, 0.5f), new float2(-210f, -28f), new float2(210f, 28f));
        _waitSlot.AttachComponent<DrawBatchRoot>().OverlayLevel = 1;
        SettingsUI.Panel(_waitSlot, DashTheme.Panel, DashTheme.OutlineStrong, DashTheme.RadiusCard);
        _waitLabel = SettingsUI.FillLabel(_waitSlot, "Text", font, DashTheme.FontBody, TextPrimary, TextHorizontalAlignment.Center, shrinkToFit: true);
        _waitSlot.ActiveSelf.Value = false;

        BuildScrollbar(area, rounded);
    }

    private void BuildRail(Slot area, IAssetProvider<FontSet>? font)
    {
        _rail = area.AddSlot("Rail");
        _rail.AttachComponent<RectTransform>();
        var element = _rail.AttachComponent<LayoutElement>();
        element.MinWidth.Value = RailWidth;
        element.PreferredWidth.Value = RailWidth;
        element.FlexibleWidth.Value = 0f;
        element.FlexibleHeight.Value = 1f;

        var ui = new UIBuilder(_rail);
        ui.Font(font).FontSize(DashTheme.FontSmall);
        _railScroll = ui.ScrollRect(out var content, background: color.Transparent);
        FillRect(_railScroll.Slot.GetComponent<RectTransform>()!, 0f, 0f, 0f, 0f);
        _railScroll.RowsActOnRelease.Value = true;
        var layout = content.Slot.AttachComponent<VerticalLayout>();
        layout.Spacing.Value = 3f;
        layout.StretchHeight.Value = false;
        layout.StretchWidth.Value = true;
        _railContent = content.Slot;
    }

    private void RebuildRail()
    {
        if (_railContent == null || _railContent.IsDestroyed)
            return;

        var signature = new System.Text.StringBuilder();
        foreach (var place in _places)
            signature.Append(place.Path).Append('|').Append(place.Label).Append('|').Append(place.State).Append('|').Append(place.Free / (1 << 30)).Append('\n');
        signature.Append(_currentPath);
        if (signature.ToString() == _railSignature)
            return;
        _railSignature = signature.ToString();

        foreach (var child in new List<Slot>(_railContent.Children))
            child.Destroy();

        bool headedFolders = false;
        AddRailHeading(DrivesHeading);
        foreach (var place in _places)
        {
            if (place.Kind == PlaceKind.Folder && !headedFolders)
            {
                AddRailHeading(FoldersHeading);
                headedFolders = true;
            }
            AddRailRow(place);
        }
    }

    private void AddRailHeading(LocaleText heading)
    {
        var slot = _railContent!.AddSlot("Heading");
        slot.AttachComponent<RectTransform>();
        BrowserParts.Height(slot, 22f);
        var text = SettingsUI.FillLabel(slot, "Text", _font, DashTheme.FontLabel, DashTheme.TextMuted, TextHorizontalAlignment.Left);
        text.Content.Value = heading.Resolve();
    }

    private void AddRailRow(FilePlace place)
    {
        var slot = _railContent!.AddSlot("Place");
        slot.AttachComponent<RectTransform>();
        BrowserParts.Height(slot, RailRowHeight);

        bool here = IsInside(_currentPath, place.Path);
        var fill = here ? DashTheme.SurfaceHover : DashTheme.Surface;
        var plate = SettingsUI.Panel(slot, fill, here ? DashTheme.Accent : DashTheme.Outline, DashTheme.RadiusControl);
        var button = slot.AttachComponent<Button>();
        var path = place.Path;
        button.Clicked += (_, _) => GoTo(path, serverOnly: false);
        var driver = button.AddStateTint(plate.Color, fill, TintBlend.Replace);
        driver.HoverColor.Value = DashTheme.SurfaceHover;
        driver.PushedColor.Value = DashTheme.SurfacePressed;

        bool dead = place.State == PlaceState.Unavailable;
        var badgeTint = dead ? DashTheme.TextMuted
            : place.Kind == PlaceKind.Network ? DashTheme.Accent
            : place.Kind == PlaceKind.Folder ? DashTheme.Warning
            : DashTheme.Positive;
        var badgeSlot = SettingsUI.Child(slot, "Badge", new float2(0f, 0.5f), new float2(0f, 0.5f), new float2(7f, -14f), new float2(37f, 14f));
        SettingsUI.Panel(badgeSlot, badgeTint.WithAlpha(0.85f), color.Transparent, 6f);
        var badge = SettingsUI.FillLabel(badgeSlot, "Text", _font, DashTheme.FontLabel, DashTheme.Backdrop, TextHorizontalAlignment.Center, shrinkToFit: true);
        badge.Content.Value = place.Badge;

        var name = SettingsUI.Label(slot, "Name", _font, DashTheme.FontSmall, dead ? DashTheme.TextDim : DashTheme.Text, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(43f, -24f), new float2(-6f, -4f));
        name.Content.Value = place.Label;

        var detail = SettingsUI.Label(slot, "Detail", _font, DashTheme.FontLabel, dead ? DashTheme.Warning : DashTheme.TextMuted, TextHorizontalAlignment.Left,
            new float2(0f, 0f), new float2(1f, 0f), new float2(43f, 4f), new float2(-6f, 22f));
        detail.Content.Value = RailDetail(place);
    }

    private static string RailDetail(FilePlace place)
    {
        if (place.State == PlaceState.Unavailable)
            return Unavailable.Resolve();
        if (place.Target.Length > 0)
            return place.Target;
        if (place.State == PlaceState.Checking)
            return place.Kind == PlaceKind.Folder ? string.Empty : Checking.Resolve();
        return place.Free >= 0 ? FreeLine.WithArgs(FileNames.FormatBytes(place.Free)).Resolve() : string.Empty;
    }

    private static bool IsInside(string path, string root)
    {
        if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(root))
            return false;
        return string.Equals(path.TrimEnd('\\', '/'), root.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase);
    }

    private void RefreshPlaces()
    {
        if (_placesBusy)
            return;
        _placesBusy = true;
        _placesAge = 0.0;
        var source = FileSources.Current;
        _ = Task.Run(async () =>
        {
            var listed = await BlockingCall.Run("drive list", FileSources.AnswerTimeout, source.ListPlaces).ConfigureAwait(false);
            _fromWorkers.Enqueue(() =>
            {
                _placesBusy = false;
                if (listed.Value != null)
                    AdoptPlaces(listed.Value, source);
            });
        });
    }

    private void AdoptPlaces(List<FilePlace> listed, IFileSource source)
    {
        // what's known stays on show until the new check lands, so the rail doesn't blink through Checking
        var known = new Dictionary<string, FilePlace>(StringComparer.OrdinalIgnoreCase);
        foreach (var place in _places)
            known[place.Path] = place;

        _places.Clear();
        foreach (var place in listed)
        {
            if (known.TryGetValue(place.Path, out var old) && place.State == PlaceState.Checking)
            {
                place.State = old.State;
                place.Free = old.Free;
                place.Total = old.Total;
                if (old.Kind != PlaceKind.Folder && old.Label.Length > 0)
                    place.Label = old.Label;
            }
            _places.Add(place);
            ProbeInBackground(place, source);
        }
        RebuildRail();
        if (_currentPath.Length == 0 && _pending == null)
            ListPlacesInGrid();
    }

    private void ProbeInBackground(FilePlace place, IFileSource source)
    {
        string root = PathInput.RootOf(place.Path);
        if (BlockingCall.StuckAt(root) > 0)
            return;
        var probing = new FilePlace { Path = place.Path, Label = place.Label, Target = place.Target, Badge = place.Badge, Kind = place.Kind, State = place.State };
        _ = Task.Run(async () =>
        {
            var outcome = await BlockingCall.Run(root, FileSources.AnswerTimeout, () =>
            {
                source.Probe(probing);
                return true;
            }).ConfigureAwait(false);
            if (!outcome.Answered || outcome.Error != null)
                probing.State = PlaceState.Unavailable;
            _fromWorkers.Enqueue(() =>
            {
                foreach (var place2 in _places)
                {
                    if (!string.Equals(place2.Path, probing.Path, StringComparison.OrdinalIgnoreCase))
                        continue;
                    place2.State = probing.State;
                    place2.Free = probing.Free;
                    place2.Total = probing.Total;
                    place2.Label = probing.Label;
                    break;
                }
                RebuildRail();
                if (_currentPath.Length == 0 && _pending == null)
                    ListPlacesInGrid();
            });
        });
    }

    private void BuildScrollbar(Slot area, RoundedRectTextureProvider? rounded)
    {
        var track = area.AddSlot("Scrollbar");
        _scrollTrack = track;
        track.AttachComponent<RectTransform>();
        // own chunk, the handle moves every scroll frame and with no chunk boundary that layout change becomes
        // a full fucking canvas rebuild of the file grid -xlinka
        track.AttachComponent<DrawBatchRoot>();
        var trackLE = track.AttachComponent<LayoutElement>();
        trackLE.MinWidth.Value = 16f;
        trackLE.PreferredWidth.Value = 16f;
        trackLE.FlexibleWidth.Value = 0f;
        trackLE.FlexibleHeight.Value = 1f;
        var trackBg = track.AttachComponent<BorderedImage>();
        ApplyRounded(trackBg, BarFill, RowBorder, rounded);

        var handleSlot = track.AddSlot("Handle");
        _scrollHandle = handleSlot.AttachComponent<RectTransform>();
        _scrollHandle.AnchorMin.Value = new float2(0f, 1f);
        _scrollHandle.AnchorMax.Value = new float2(1f, 1f);
        _scrollHandle.OffsetMin.Value = new float2(2f, -60f);
        _scrollHandle.OffsetMax.Value = new float2(-2f, 0f);
        var handleBg = handleSlot.AttachComponent<BorderedImage>();
        ApplyRounded(handleBg, ScrollHandleColor, new color(0f, 0f, 0f, 0f), rounded);

        var interaction = DashScrollbar.CreateHandleInteraction(handleSlot, handleBg.Tint);
        interaction.Pressed += OnHandlePress;
        interaction.Dragged += OnHandleDrag;
        interaction.Released += OnHandleRelease;
    }

    private void OnHandlePress(UIInteractionContext context)
    {
        _handlePressY = context.LocalPoint.y;
        _handlePressScroll = _scroll?.AbsolutePosition.y ?? 0f;
        _handleTarget = _handlePressScroll;
        _handleDragging = false;
    }

    private void OnHandleDrag(UIInteractionContext context)
    {
        if (_scroll == null || _viewportRect == null || _contentRect == null)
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
        // handle down with local Y decreasing scrolls content down
        float deltaY = context.LocalPoint.y - _handlePressY;
        float scrolled = _handlePressScroll - deltaY * (maxScroll / travel);
        // no explicit canvas dirty, parameterless MarkDirty() is a full rebuild of the grid on every drag frame, ffs -xlinka
        _handleTarget = System.Math.Clamp(scrolled, 0f, maxScroll);
        _handleDragging = true;
        float shown = DashScrollbar.Follow(_scroll.AbsolutePosition.y, _handleTarget, World);
        _scroll.AbsolutePosition = new float2(0f, System.Math.Clamp(shown, 0f, maxScroll));
    }

    // on release the list lands where the last drag frame put it, not where the release jolted it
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
        if (_scroll == null || _scrollTrack == null || _scrollHandle == null
            || _viewportRect == null || _contentRect == null)
            return;
        float viewportHeight = _viewportRect.ArrangedRect.height;
        if (viewportHeight <= LaidOutViewportFloor)
        {
            if (_scrollHandleRetries++ < 30)
                World?.RunInUpdates(1, UpdateScrollHandle);
            return;
        }
        _scrollHandleRetries = 0;

        float contentHeight = _contentRect.ArrangedRect.height;
        if (contentHeight <= 0f)
        {
            if (_scrollHandleRetries++ < 30)
                World?.RunInUpdates(1, UpdateScrollHandle);
            return;
        }

        float maxScroll = MathF.Max(0f, contentHeight - viewportHeight);
        // gate ActiveSelf writes, Sync.Value isnt change gated so an unchanged write runs MarkVisibilityDirty()
        // with root re-mesh + reconcile every bloody scroll frame -xlinka
        if (maxScroll <= 0.5f)
        {
            if (_scrollTrack.ActiveSelf.Value)
                _scrollTrack.ActiveSelf.Value = false; // everything fits, hide the bar
            if (_scroll.NormalizedPosition.y != 0f)
                _scroll.NormalizedPosition = float2.Zero;
            return;
        }
        if (!_scrollTrack.ActiveSelf.Value)
            _scrollTrack.ActiveSelf.Value = true;
        if (_scroll.AbsolutePosition.y > maxScroll)
            _scroll.AbsolutePosition = new float2(0f, maxScroll);
        float handleHeight = MathF.Max(30f, viewportHeight * (viewportHeight / contentHeight));
        float fraction = System.Math.Clamp(_scroll.AbsolutePosition.y / maxScroll, 0f, 1f);
        float offset = fraction * (viewportHeight - handleHeight);
        _scrollHandle.OffsetMax.Value = new float2(-2f, -offset);
        _scrollHandle.OffsetMin.Value = new float2(2f, -(offset + handleHeight));
    }

    // status under the grid, selection or error. no controls here, every button is in the top row
    private void BuildStatusLine(Slot root, IAssetProvider<FontSet>? font)
    {
        var status = root.AddSlot("Status");
        status.AttachComponent<RectTransform>();
        var le = status.AttachComponent<LayoutElement>();
        le.MinHeight.Value = 24f;
        le.PreferredHeight.Value = 24f;
        var ib = new UIBuilder(status);
        ib.Font(font).FontSize(13f);
        _statusLabel = ib.Text(PressHint, 13f, TextDim);
        _statusLabel.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        _statusLabel.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        _statusLabel.WordWrap.Value = false;
        _statusLabel.Ellipsis.Value = true;
        FillRect(_statusLabel.RectTransform!, 4f, 4f, 0f, 0f);
    }

    private static Slot AddToolButton(Slot parent, LocaleText label, Action onClick, IAssetProvider<FontSet>? font, RoundedRectTextureProvider? rounded, float width)
    {
        var slot = parent.AddSlot(label.Fallback ?? "Button");
        slot.AttachComponent<RectTransform>();
        var le = slot.AttachComponent<LayoutElement>();
        if (width > 0f)
        {
            // shrinks to 60% in a narrow window, label with it
            le.MinWidth.Value = MathF.Round(width * 0.6f);
            le.PreferredWidth.Value = width;
        }
        else
        {
            le.MinWidth.Value = 80f;
            le.FlexibleWidth.Value = 1f;
        }
        le.MinHeight.Value = 40f;
        le.PreferredHeight.Value = 40f;
        var img = slot.AttachComponent<BorderedImage>();
        ApplyRounded(img, ToolFill, RowBorder, rounded);
        var b = new UIBuilder(slot);
        b.Font(font).FontSize(13f);
        var t = b.Text(label, 13f, TextPrimary);
        t.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
        t.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        t.AutoSizeHorizontal.Value = true;
        t.AutoSizeFloor.Value = 10f;
        t.Ellipsis.Value = true;
        FillRect(t.RectTransform!, 0f, 0f, 0f, 0f);
        var btn = slot.AttachComponent<Button>();
        btn.Clicked += (_, _) => onClick();
        // DisabledColor too, the screen builds inactive and the drivers first Apply paints disabled grey and
        // never fucking revisits it -xlinka
        var toolDriver = btn.AddStateTint(img.Tint, ToolFill, TintBlend.Replace);
        toolDriver.HoverColor.Value = DashTheme.SurfaceHover;
        toolDriver.PushedColor.Value = DashTheme.SurfacePressed;
        toolDriver.DisabledColor.Value = ToolFill;
        toolDriver.Apply();
        return slot;
    }

    private static void ApplyRounded(BorderedImage img, color tint, color border, RoundedRectTextureProvider? rounded)
    {
        img.Tint.Value = tint;
        img.BorderTint.Value = border;
        img.BorderThickness.Value = DashTheme.OutlineWidth;
        if (rounded != null)
        {
            img.Texture.Target = rounded;
            img.NineSlice.Value = true;
            img.Borders.Value = new float4(12f, 12f, 12f, 12f);
        }
    }

    private static void FillRect(RectTransform rect, float left, float right, float top, float bottom)
    {
        rect.AnchorMin.Value = float2.Zero;
        rect.AnchorMax.Value = float2.One;
        rect.OffsetMin.Value = new float2(left, bottom);
        rect.OffsetMax.Value = new float2(-right, -top);
    }

    // GETTING AROUND

    private void SubmitPath(string typed)
    {
        _pathSubmitted = true;
        var result = PathInput.Normalize(typed, _currentPath, OperatingSystem.IsWindows());
        if (!result.Ok)
        {
            MarkPath(wrong: true);
            Say(result.Problem.Resolve(), DashTheme.Negative);
            return;
        }
        GoTo(result.Path!, result.ServerOnly, typed: true);
    }

    private void RestorePathIfAbandoned()
    {
        if (_pathSubmitted || _pathInput == null || _pathInput.IsDestroyed || _pathInput.IsFocused)
            return;
        ShowPathInBox();
    }

    private void ShowPathInBox()
    {
        MarkPath(wrong: false);
        if (_pathInput is { IsDestroyed: false, IsFocused: false } && _pathInput.Text.Value != _currentPath)
            _pathInput.Text.Value = _currentPath;
    }

    private void MarkPath(bool wrong)
    {
        _pathWrong = wrong;
        if (_pathPanel is { IsDestroyed: false })
            SettingsUI.SetPaint(_pathPanel, DashTheme.Field, wrong ? DashTheme.Negative : DashTheme.Outline);
    }

    private void Say(string text, in color tint)
    {
        if (_statusLabel == null)
            return;
        _statusLabel.Content.Value = text;
        _statusLabel.Color.Value = tint;
    }

    private void GoTo(string path, bool serverOnly, string? select = null, bool typed = false)
    {
        _pending?.Abandon();
        _pendingSelect = select;
        _pendingTyped = typed;
        _pendingCommitted = false;
        Say(string.Empty, TextDim);
        AskForAccess(path);
        _pending = FolderListing.Start(path, serverOnly, FileSources.Current);
    }

    private void Refresh()
    {
        if (!IsExecutionAllowed)
            return;
        RefreshPlaces();
        if (_currentPath.Length == 0)
        {
            ListPlacesInGrid();
            return;
        }
        GoTo(_currentPath, IsServerRoot(_currentPath), select: _selectedName);
    }

    private static bool IsServerRoot(string path)
        => path.StartsWith(@"\\", StringComparison.Ordinal)
           && path.Substring(2).Split('\\', StringSplitOptions.RemoveEmptyEntries).Length == 1;

    private void GoUp()
    {
        if (!IsExecutionAllowed || _currentPath.Length == 0)
            return;
        string parent = PathInput.Parent(_currentPath);
        if (parent.Length == 0)
        {
            ShowComputer();
            return;
        }
        GoTo(parent, IsServerRoot(parent));
    }

    private void ShowComputer()
    {
        _pending?.Abandon();
        _pending = null;
        _startingUp = false;
        ShowWait(null);
        _currentPath = string.Empty;
        _selectedName = null;
        ShowPathInBox();
        Say(PressHint.Resolve(), TextDim);
        SetSearchQuietly();
        ListPlacesInGrid();
        RefreshPlaces();
        _railSignature = string.Empty;
        RebuildRail();
    }

    private void ListPlacesInGrid()
    {
        _entries.Clear();
        foreach (var place in _places)
        {
            if (place.Kind != PlaceKind.Folder)
                _entries.Add(new Entry(place.Label, true, 0, place));
        }
        ApplyFilter(resetScroll: false);
    }

    private void SetSearchQuietly()
    {
        if (_search.Length > 0)
            SetSearch(string.Empty);
    }

    private void PumpListing()
    {
        var job = _pending;
        if (job == null)
            return;

        double timeout = FileSources.AnswerTimeout.TotalSeconds;
        if (!job.HasSign && !job.Finished)
        {
            if (job.Seconds > timeout)
            {
                job.Abandon();
                Failed(job, Silent.WithArgs(job.Path).Resolve());
                return;
            }
            if (job.Seconds > WaitShowsAfter)
                ShowWait(Waiting.WithArgs(job.Path, (int)job.Seconds).Resolve());
            return;
        }

        if (!job.Finished && job.Kind != PathKind.Folder)
            return;

        if (job.Finished)
        {
            if (job.Error != null)
            {
                Failed(job, Describe(job.Path, job.Error));
                return;
            }
            if (job.Kind == PathKind.Missing)
            {
                Failed(job, NotThere.WithArgs(job.Path).Resolve());
                return;
            }
            if (job.Kind == PathKind.File)
            {
                string parent = PathInput.Parent(job.Path);
                string name = Path.GetFileName(job.Path);
                _pending = null;
                GoTo(parent, false, name, _pendingTyped);
                return;
            }
        }

        if (!_pendingCommitted)
            Commit(job);

        while (job.TryTakeBatch(out var rows))
            AddRows(rows);

        if (job.Finished)
        {
            Landed(job);
            return;
        }

        if (job.SecondsSinceSign > timeout)
        {
            job.Abandon();
            _pending = null;
            ShowWait(null);
            Say(Stopped.WithArgs(job.Path, _entries.Count.ToString("N0")).Resolve(), DashTheme.Warning);
            return;
        }

        if (_entries.Count == 0)
        {
            if (job.Seconds > WaitShowsAfter)
                ShowWait(Waiting.WithArgs(job.Path, (int)job.Seconds).Resolve());
        }
        else
        {
            ShowWait(null);
            Say(SoFar.WithArgs(_entries.Count.ToString("N0")).Resolve(), TextDim);
        }
    }

    private void Commit(FolderListing job)
    {
        _pendingCommitted = true;
        _startingUp = false;
        _currentPath = job.Path;
        _selectedName = _pendingSelect;
        ShowPathInBox();
        SetSearchQuietly();
        _entries.Clear();
        _filtered.Clear();
        if (_scroll != null)
            _scroll.AbsolutePosition = float2.Zero;
        FitContentHeight();
        _boundFirstRow = -1;
        RelayoutVirtual(force: true);
        RememberFolder(job.Path);
        _railSignature = string.Empty;
        RebuildRail();
    }

    private static void RememberFolder(string path)
    {
        if (Settings.ReadValue(LastFolderKey, string.Empty) != path)
            Settings.WriteValue(LastFolderKey, path);
    }

    private void AddRows(FileRow[] rows)
    {
        var filter = _search;
        foreach (var row in rows)
        {
            var entry = new Entry(row);
            _entries.Add(entry);
            if (filter.Length == 0 || row.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
                _filtered.Add(entry);
        }
        FitContentHeight();
        RelayoutVirtual(force: true);
        UpdateScrollHandle();
    }

    private void Landed(FolderListing job)
    {
        _pending = null;
        ShowWait(null);
        _entries.Clear();
        var sorted = job.Sorted ?? Array.Empty<FileRow>();
        foreach (var row in sorted)
            _entries.Add(new Entry(row));
        ApplyFilter(resetScroll: false);

        if (_landingNote != null)
        {
            Say(_landingNote, DashTheme.Warning);
            _landingNote = null;
        }
        else if (job.HitCap)
            Say(Capped.WithArgs(_entries.Count.ToString("N0")).Resolve(), DashTheme.Warning);
        else if (_selectedName != null && FindEntry(_selectedName, out var selected))
        {
            ShowSelected(selected);
            ScrollToEntry(_selectedName);
        }
        else if (_heldFile is { IsDestroyed: false } held)
            Say(HoldingFile.WithArgs(held.SafeName).Resolve(), DashTheme.Accent);
        else if (_entries.Count == 0)
            Say(job.ServerOnly ? NoShares.WithArgs(job.Path).Resolve() : Empty.Resolve(), TextDim);
        else
            Say(PressHint.Resolve(), TextDim);
    }

    private void Failed(FolderListing job, string message)
    {
        if (ReferenceEquals(_pending, job))
            _pending = null;
        ShowWait(null);
        bool startup = _startingUp;
        _startingUp = false;
        if (startup)
        {
            GoTo(Documents(), serverOnly: false);
            _landingNote = LastGone.Resolve();
            return;
        }
        if (_pendingTyped)
            MarkPath(wrong: true);
        else
            ShowPathInBox();
        Say(message, DashTheme.Negative);
    }

    private static string Describe(string path, Exception error)
    {
        switch (error)
        {
            case UnauthorizedAccessException:
                return NoAccess.WithArgs(path).Resolve();
            case DirectoryNotFoundException:
            case FileNotFoundException:
                return NotThere.WithArgs(path).Resolve();
        }
        // ERROR_BAD_NETPATH, BAD_NET_NAME, NOT_READY, NETWORK_UNREACHABLE, NO_NET_OR_BAD_PATH, SEM_TIMEOUT
        int code = error.HResult & 0xFFFF;
        if (code is 53 or 67 or 21 or 1231 or 1203 or 121 or 64 or 59)
            return Offline.WithArgs(path).Resolve();
        return CantOpen.WithArgs(path, error.Message).Resolve();
    }

    private void ShowWait(string? text)
    {
        if (_waitLabel == null || _waitLabel.IsDestroyed || _waitSlot == null)
            return;
        bool show = text != null;
        if (_waitSlot.ActiveSelf.Value != show)
            _waitSlot.ActiveSelf.Value = show;
        if (show && _waitLabel.Content.Value != text)
            _waitLabel.Content.Value = text!;
    }

    public void SetSearch(string text)
    {
        text ??= string.Empty;
        if (_search == text) return;
        _search = text;
        if (_searchLabel != null)
        {
            if (text.Length == 0)
            {
                _searchLabel.Content.Value = SearchHint.Resolve();
                _searchLabel.Color.Value = TextDim;
            }
            else
            {
                _searchLabel.Content.Value = text;
                _searchLabel.Color.Value = TextPrimary;
            }
        }
        ApplyFilter();
    }

    private void ApplyFilter(bool resetScroll = true)
    {
        if (_contentSlot == null) return;

        _filtered.Clear();
        var filter = _search;
        foreach (var e in _entries)
        {
            if (filter.Length > 0 && !e.Name.Contains(filter, StringComparison.OrdinalIgnoreCase))
                continue;
            _filtered.Add(e);
        }

        FitContentHeight();

        // force a re-bind so no pooled card shows a stale entry. not laid out yet means OnUpdate picks it up
        if (_scroll != null && resetScroll)
            _scroll.AbsolutePosition = float2.Zero;
        _boundFirstRow = -1;
        RelayoutVirtual(force: true);

        UpdateScrollHandle();
        World?.RunInUpdates(2, UpdateScrollHandle);
    }

    // sized to the FULL list so the scroll range is right, only on-screen cards are built
    private void FitContentHeight()
    {
        int rows = (_filtered.Count + _columns - 1) / _columns;
        if (rows < 1) rows = 1;
        SetContentHeight(rows * CardHeight + (rows - 1) * CardSpacing + ContentPad * 2f);
    }

    private void SetContentHeight(float height)
    {
        if (_contentRect == null) return;
        _contentRect.OffsetMin.Value = new float2(0f, -height);
        _contentRect.OffsetMax.Value = new float2(0f, 0f);
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (!IsExecutionAllowed)
            return;
        FitToolbar();
        while (_fromWorkers.TryDequeue(out var work))
            work();
        PumpListing();
        UpdateAccess();

        _placesAge += delta;
        if (_placesAge >= PlacesEverySeconds)
            RefreshPlaces();

        _heldAge += delta;
        if (_heldAge >= HeldCheckEverySeconds)
        {
            _heldAge = 0.0;
            CheckHeldFile();
        }

        // driven from the frame loop so it binds once the viewport lays out and keeps up with scroll/resize
        // cheap early-out when no row boundary was crossed -xlinka
        RelayoutVirtual(force: false);
    }

    private void OnScrollChanged()
    {
        UpdateScrollHandle();
        RelayoutVirtual(force: false);
    }

    // early-out when no row boundary was crossed
    // ring buffer mapping, entry E -> pool slot E % poolCount, so only the wrapped row re-binds not every visible card -xlinka
    private void RelayoutVirtual(bool force)
    {
        if (_contentSlot == null || _contentRect == null || _viewportRect == null || _scroll == null)
            return;

        float viewportH = _viewportRect.ArrangedRect.height;
        float contentW = _contentRect.ArrangedRect.width;
        if (viewportH <= LaidOutViewportFloor || contentW <= 0f)
        {
            // not laid out yet, no retry, OnUpdate re-drives every frame and binds when the rects come up
            // a self scheduling retry raced the first open layout hitch and left the bloody grid empty -xlinka
            return;
        }

        int cols = System.Math.Clamp((int)MathF.Floor((contentW - 2f * ContentPad + CardSpacing) / (MinCardWidth + CardSpacing)), 1, MaxColumns);
        if (cols != _columns)
        {
            _columns = cols;
            FitContentHeight();
            force = true;
        }
        float rowStride = CardHeight + CardSpacing;
        int visibleRows = (int)MathF.Ceiling(viewportH / rowStride) + BufferRows;
        int poolCount = System.Math.Max(1, visibleRows * cols);
        EnsurePool(poolCount);

        float cardW = (contentW - 2f * ContentPad - (cols - 1) * CardSpacing) / cols;
        if (cardW <= 0f)
            return;

        // width change moves every card, full re-bind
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

        int startEntry = firstRow * cols;
        int endEntry = System.Math.Min(_filtered.Count, (firstRow + visibleRows) * cols);

        for (int e = startEntry; e < endEntry; e++)
        {
            var card = _pool[e % poolCount];
            if (card.EntryIndex == e && card.Active)
                continue;
            BindCard(card, _filtered[e], e, e / cols, e % cols, cardW);
        }

        // hide cards outside the window, only happens at the list ends, a steady scroll reuses all
        for (int i = 0; i < _pool.Count; i++)
        {
            var card = _pool[i];
            if (card.Active && (card.EntryIndex < startEntry || card.EntryIndex >= endEntry))
            {
                if (card.Slot.ActiveSelf.Value) card.Slot.ActiveSelf.Value = false;
                card.Active = false;
            }
        }
    }

    private void EnsurePool(int count)
    {
        if (_contentSlot == null) return;
        while (_pool.Count < count)
        {
            var card = new CardView();
            var slot = _contentSlot.AddSlot("Card");
            slot.ActiveSelf.Value = false;
            card.Slot = slot;

            card.Rect = slot.AttachComponent<RectTransform>();
            // anchored top-left, BindCard places each card by pixel offset from there
            card.Rect.AnchorMin.Value = new float2(0f, 1f);
            card.Rect.AnchorMax.Value = new float2(0f, 1f);

            card.Bg = slot.AttachComponent<BorderedImage>();
            ApplyRounded(card.Bg, FileColor, RowBorder, _rounded);

            // folder shape same as the inventory, a tab over a body in the folder tint
            card.FolderArt = slot.AddSlot("Folder");
            var folderRect = card.FolderArt.AttachComponent<RectTransform>();
            folderRect.AnchorMin.Value = new float2(0.5f, 1f);
            folderRect.AnchorMax.Value = new float2(0.5f, 1f);
            folderRect.OffsetMin.Value = new float2(-26f, -TileArtHeight + 10f);
            folderRect.OffsetMax.Value = new float2(26f, -10f);
            var folderBody = card.FolderArt.AddSlot("Body");
            var bodyRect = folderBody.AttachComponent<RectTransform>();
            bodyRect.AnchorMin.Value = float2.Zero;
            bodyRect.AnchorMax.Value = float2.One;
            bodyRect.OffsetMin.Value = float2.Zero;
            bodyRect.OffsetMax.Value = new float2(0f, -9f);
            BrowserParts.Panel(folderBody, new color(FolderColor.r, FolderColor.g, FolderColor.b, 0.85f), 5f);
            var folderTab = card.FolderArt.AddSlot("Tab");
            var tabRect = folderTab.AttachComponent<RectTransform>();
            tabRect.AnchorMin.Value = new float2(0f, 1f);
            tabRect.AnchorMax.Value = new float2(0f, 1f);
            tabRect.OffsetMin.Value = new float2(0f, -9f);
            tabRect.OffsetMax.Value = new float2(22f, 0f);
            BrowserParts.Panel(folderTab, FolderColor, 3f);

            // file type badge on its class colour
            card.BadgeSlot = slot.AddSlot("Badge");
            var badgeRect = card.BadgeSlot.AttachComponent<RectTransform>();
            badgeRect.AnchorMin.Value = new float2(0.5f, 1f);
            badgeRect.AnchorMax.Value = new float2(0.5f, 1f);
            badgeRect.OffsetMin.Value = new float2(-28f, -TileArtHeight + 12f);
            badgeRect.OffsetMax.Value = new float2(28f, -12f);
            card.Badge = BrowserParts.Panel(card.BadgeSlot, FileColor, 8f);
            var badgeBuilder = new UIBuilder(card.BadgeSlot);
            badgeBuilder.Font(_font).FontSize(12f);
            card.BadgeLabel = badgeBuilder.Text(string.Empty, 12f, TextPrimary);
            card.BadgeLabel.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
            card.BadgeLabel.VerticalAlignment.Value = TextVerticalAlignment.Middle;
            FillRect(card.BadgeLabel.RectTransform!, 2f, 2f, 2f, 2f);

            var nameSlot = slot.AddSlot("Name");
            var nameRect = nameSlot.AttachComponent<RectTransform>();
            nameRect.AnchorMin.Value = new float2(0f, 0f);
            nameRect.AnchorMax.Value = new float2(1f, 0f);
            nameRect.OffsetMin.Value = new float2(6f, 4f);
            nameRect.OffsetMax.Value = new float2(-6f, CardHeight - TileArtHeight - 2f);
            var nameBuilder = new UIBuilder(nameSlot);
            nameBuilder.Font(_font).FontSize(11f);
            card.Label = nameBuilder.Text(string.Empty, 11f, TextPrimary);
            card.Label.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
            card.Label.VerticalAlignment.Value = TextVerticalAlignment.Middle;
            card.Label.WordWrap.Value = true;
            card.Label.Ellipsis.Value = true;
            FillRect(card.Label.RectTransform!, 0f, 0f, 0f, 0f);

            // reads the cards live path/type not a captured value, cards recycle to other entries on scroll -xlinka
            var captured = card;
            var btn = slot.AttachComponent<Button>();
            btn.Clicked += (_, _) =>
            {
                var now = DateTime.UtcNow;
                bool second = _lastPressPath != null
                    && string.Equals(_lastPressPath, captured.Path, StringComparison.OrdinalIgnoreCase)
                    && (now - _lastPress).TotalSeconds <= DoublePressSeconds;
                _lastPress = now;
                _lastPressPath = captured.Path;
                if (!second)
                {
                    Select(captured);
                    return;
                }
                _lastPressPath = null;
                if (captured.IsDirectory)
                {
                    GoTo(captured.Path, serverOnly: false);
                    return;
                }
                Select(captured);
                SpawnImport(captured.Path);
            };

            _pool.Add(card);
        }
    }

    private void BindCard(CardView card, in Entry entry, int entryIndex, int row, int col, float cardW)
    {
        card.EntryIndex = entryIndex;
        card.Name = entry.Name;
        card.Path = entry.Place?.Path ?? JoinPath(_currentPath, entry.Name);
        card.IsDirectory = entry.IsDirectory;
        card.Size = entry.Size;
        card.Place = entry.Place;
        card.BaseColor = FileColor;
        card.Label.Content.Value = entry.Name;
        card.Bg.Tint.Value = entry.Name == _selectedName ? Highlight(card.BaseColor) : card.BaseColor;

        bool folder = entry.IsDirectory && entry.Place == null;
        if (card.FolderArt.ActiveSelf.Value != folder)
            card.FolderArt.ActiveSelf.Value = folder;
        if (card.BadgeSlot.ActiveSelf.Value == folder)
            card.BadgeSlot.ActiveSelf.Value = !folder;
        if (entry.Place is { } place)
        {
            bool dead = place.State == PlaceState.Unavailable;
            var tint = dead ? DashTheme.TextMuted : place.Kind == PlaceKind.Network ? DashTheme.Accent : DashTheme.Positive;
            card.Badge.Color.Value = tint.WithAlpha(0.85f);
            card.BadgeLabel.Content.Value = place.Badge;
            card.BadgeLabel.Color.Value = DashTheme.Backdrop;
            card.Label.Content.Value = dead ? DriveUnavailable.WithArgs(entry.Name).Resolve() : entry.Name;
        }
        else if (!folder)
        {
            var known = FileTints.For(entry.Name);
            card.Badge.Color.Value = known is { } tint ? tint.WithAlpha(0.85f) : DashTheme.Field;
            card.BadgeLabel.Content.Value = FileNames.Badge(entry.Name);
            card.BadgeLabel.Color.Value = known != null ? DashTheme.Backdrop : TextDim;
        }

        float x = ContentPad + col * (cardW + CardSpacing);
        float y = ContentPad + row * (CardHeight + CardSpacing);
        card.Rect.OffsetMin.Value = new float2(x, -(y + CardHeight));
        card.Rect.OffsetMax.Value = new float2(x + cardW, -y);

        if (!card.Active)
        {
            card.Slot.ActiveSelf.Value = true;
            card.Active = true;
        }
    }

    private static string JoinPath(string folder, string name)
    {
        try { return Path.Combine(folder, name); }
        catch (ArgumentException) { return folder + Path.DirectorySeparatorChar + name; }
    }

    private bool FindEntry(string name, out Entry found)
    {
        foreach (var entry in _entries)
        {
            if (string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                found = entry;
                return true;
            }
        }
        found = default;
        return false;
    }

    private void ScrollToEntry(string name)
    {
        if (_scroll == null)
            return;
        for (int i = 0; i < _filtered.Count; i++)
        {
            if (!string.Equals(_filtered[i].Name, name, StringComparison.OrdinalIgnoreCase))
                continue;
            int row = i / System.Math.Max(1, _columns);
            float y = ContentPad + row * (CardHeight + CardSpacing);
            _scroll.AbsolutePosition = new float2(0f, y);
            RelayoutVirtual(force: true);
            UpdateScrollHandle();
            return;
        }
    }

    private void Select(CardView card)
    {
        _selectedName = card.Name;
        for (int i = 0; i < _pool.Count; i++)
        {
            var c = _pool[i];
            if (c.Active)
                c.Bg.Tint.Value = c.Name == _selectedName ? Highlight(c.BaseColor) : c.BaseColor;
        }
        ShowSelected(new Entry(card.Name, card.IsDirectory, card.Size, card.Place));
    }

    // uses what the listing already read, asking the disk here costs a frame on a slow drive
    private void ShowSelected(in Entry entry)
    {
        if (_statusLabel == null)
            return;
        if (entry.Place is { } place)
        {
            string line = place.State == PlaceState.Unavailable
                ? DriveUnavailable.WithArgs(place.Path).Resolve()
                : place.Free >= 0 ? DriveFacts.WithArgs(place.Path, FileNames.FormatBytes(place.Free), FileNames.FormatBytes(place.Total)).Resolve()
                : place.Path;
            Say(line, TextPrimary);
            return;
        }
        if (entry.IsDirectory)
        {
            Say(FolderPressAgain.WithArgs(entry.Name).Resolve(), TextPrimary);
            return;
        }
        Say($"{entry.Name}  ·  {FileNames.FormatBytes(entry.Size)}", TextPrimary);
    }

    private void OpenFolderHere()
    {
        if (string.IsNullOrEmpty(_currentPath))
        {
            Say(PickDrive.Resolve(), DashTheme.Warning);
            return;
        }
        SpawnImport(_currentPath, folder: true);
    }

    private void ImportSelectedRaw()
    {
        if (_selectedName == null || !FindEntry(_selectedName, out var entry) || entry.IsDirectory)
        {
            Say(PickFirst.Resolve(), DashTheme.Warning);
            return;
        }
        SpawnImport(JoinPath(_currentPath, entry.Name), raw: true);
    }

    // not this screens world, thats the userspace overlay and an import there is invisible to the session -xlinka
    private static World? FocusedWorld => Lumora.Core.Engine.Current?.WorldManager?.FocusedWorld;

    // class from the name only, the listing already knows file vs folder and asking the disk blocks on a drive that went away
    private void SpawnImport(string path, bool folder = false, bool raw = false)
    {
        if (!IsExecutionAllowed) return;
        var world = FocusedWorld;
        if (world == null)
            return;

        var kind = folder ? AssetKind.Folder : raw ? AssetKind.Unknown : AssetHelper.ClassifyName(path);
        // on that worlds own update, from this screens it races the sessions sync thread. the pose too, its wall check
        // casts into that worlds physics -xlinka
        world.RunSynchronously(() =>
        {
            if (world.IsDestroyed)
                return;
            var (position, rotation) = ResolveSpawnPose(world);
            ImportDispatcher.Import(kind, new[] { path }, world, position, rotation);
        });
    }

    private static (float3 position, floatQ rotation) ResolveSpawnPose(World world)
    {
        // in front of the user in the world being imported INTO. this screen's world is the overlay, its coordinates
        // mean nothing in the target world -xlinka
        if (InspectorSpawnPose.TryInFront(world, InspectorSpawnPose.PanelDistance, out var position, out var rotation))
            return (position, rotation);
        // no local user yet so world origin, not an overlay space coordinate that happens to parse as a position
        var root = world.RootSlot;
        return (root?.GlobalPosition ?? float3.Zero, root?.GlobalRotation ?? floatQ.Identity);
    }

    // SAVING WHAT'S IN THE HAND

    private void CheckHeldFile()
    {
        var file = FindHeldFile();
        if (ReferenceEquals(file, _heldFile))
            return;
        _heldFile = file;
        if (_saveHereButton is { IsDestroyed: false })
            _saveHereButton.ActiveSelf.Value = file != null;
        if (file != null && _pending == null)
            Say(HoldingFile.WithArgs(file.SafeName).Resolve(), DashTheme.Accent);
    }

    private static CarriedFile? FindHeldFile()
    {
        var root = FocusedWorld?.LocalUser?.Root?.Slot;
        if (root == null)
            return null;
        foreach (var hand in OwnParts.Components<HandTool>(root))
        {
            if (hand.Grabber is not { } grabber)
                continue;
            foreach (var held in grabber.GrabbedObjects)
            {
                if (held is Component { Slot: { IsDestroyed: false } slot } && slot.GetComponentInChildren<CarriedFile>() is { } file)
                    return file;
            }
        }
        return null;
    }

    private void SaveHeldHere()
    {
        if (_heldFile is not { IsDestroyed: false } file)
            return;
        if (_currentPath.Length == 0)
        {
            Say(PickDrive.Resolve(), DashTheme.Warning);
            return;
        }
        var folder = _currentPath;
        var dashWorld = World;
        file.World?.RunSynchronously(() =>
        {
            if (file.IsDestroyed)
                return;
            // a notice would sit under the dash, so the answer goes on this screen's status line
            if (!file.MayTake(out var refusal))
            {
                dashWorld?.RunSynchronously(() => Say(refusal ?? string.Empty, DashTheme.Warning));
                return;
            }
            file.OpenSavePanel(folder);
            // the panel stands in the world, and a beam on the dash never reaches it
            dashWorld?.RunSynchronously(() => UserspaceDashboard.LocalInstance?.Close());
        });
    }

    // NEW FOLDER

    private void BuildNewFolderModal(Slot root, IAssetProvider<FontSet>? font, RoundedRectTextureProvider? rounded)
    {
        var modal = root.AddSlot("NewFolderModal");
        var modalRect = modal.AttachComponent<RectTransform>();
        modalRect.AnchorMin.Value = float2.Zero;
        modalRect.AnchorMax.Value = float2.One;
        modalRect.OffsetMin.Value = float2.Zero;
        modalRect.OffsetMax.Value = float2.Zero;
        modal.AttachComponent<SkipLayout>();
        modal.ActiveSelf.Value = false;
        _newFolderSlot = modal;

        var backdrop = modal.AttachComponent<Image>();
        backdrop.Tint.Value = new color(0f, 0f, 0f, 0.78f);
        modal.AttachComponent<PointerBlocker>();

        var panel = modal.AddSlot("Panel");
        var panelRect = panel.AttachComponent<RectTransform>();
        panelRect.AnchorMin.Value = new float2(0.5f, 0.5f);
        panelRect.AnchorMax.Value = new float2(0.5f, 0.5f);
        panelRect.OffsetMin.Value = new float2(-180f, -110f);
        panelRect.OffsetMax.Value = new float2(180f, 110f);

        var panelBg = panel.AttachComponent<BorderedImage>();
        panelBg.Tint.Value = new color(0.10f, 0.09f, 0.16f, 1f);
        panelBg.BorderTint.Value = new color(0.62f, 0.56f, 0.92f, 0.95f);
        panelBg.BorderThickness.Value = DashTheme.OutlineWidth;
        if (rounded != null)
        {
            panelBg.Texture.Target = rounded;
            panelBg.NineSlice.Value = true;
            panelBg.Borders.Value = new float4(12f, 12f, 12f, 12f);
        }

        var layout = panel.AttachComponent<VerticalLayout>();
        layout.Spacing.Value = 10f;
        layout.PaddingLeft.Value = 18f;
        layout.PaddingRight.Value = 18f;
        layout.PaddingTop.Value = 18f;
        layout.PaddingBottom.Value = 18f;
        layout.StretchWidth.Value = true;
        layout.StretchHeight.Value = false;

        AddDialogRow(panel, "Title", 26f, b =>
        {
            var t = b.Text(NewFolderTitle, 16f, TextPrimary);
            t.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
            t.VerticalAlignment.Value = TextVerticalAlignment.Middle;
            FillRect(t.RectTransform!, 0f, 0f, 0f, 0f);
        }, font, 16f);

        var inputSlot = panel.AddSlot("Input");
        inputSlot.AttachComponent<RectTransform>();
        var inputLE = inputSlot.AttachComponent<LayoutElement>();
        inputLE.MinHeight.Value = 40f;
        inputLE.PreferredHeight.Value = 40f;
        var inputBg = inputSlot.AttachComponent<BorderedImage>();
        ApplyRounded(inputBg, BarFill, RowBorder, rounded);
        var inputBuilder = new UIBuilder(inputSlot);
        inputBuilder.Font(font).FontSize(14f);
        _newFolderNameText = inputBuilder.Text(NewFolderHint, 14f, TextDim);
        _newFolderNameText.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
        _newFolderNameText.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        FillRect(_newFolderNameText.RectTransform!, 14f, 14f, 0f, 0f);

        AddDialogRow(panel, "Error", 18f, b =>
        {
            _newFolderErrorText = b.Text(string.Empty, 11f, new color(1f, 0.45f, 0.45f, 1f));
            _newFolderErrorText.HorizontalAlignment.Value = TextHorizontalAlignment.Left;
            _newFolderErrorText.VerticalAlignment.Value = TextVerticalAlignment.Middle;
            FillRect(_newFolderErrorText.RectTransform!, 0f, 0f, 0f, 0f);
        }, font, 11f);

        var spacer = panel.AddSlot("Spacer");
        spacer.AttachComponent<RectTransform>();
        spacer.AttachComponent<LayoutElement>().FlexibleHeight.Value = 1f;

        var btnRow = panel.AddSlot("Buttons");
        btnRow.AttachComponent<RectTransform>();
        var btnRowLE = btnRow.AttachComponent<LayoutElement>();
        btnRowLE.MinHeight.Value = 40f;
        btnRowLE.PreferredHeight.Value = 40f;
        var bh = btnRow.AttachComponent<HorizontalLayout>();
        bh.Spacing.Value = 8f;
        bh.StretchWidth.Value = true;
        bh.StretchHeight.Value = true;

        AddToolButton(btnRow, NewFolderCancel, CloseNewFolderDialog, font, rounded, 0f);
        AddToolButton(btnRow, NewFolderCreate, ConfirmNewFolder, font, rounded, 0f);
    }

    private static void AddDialogRow(Slot panel, string name, float height, Action<UIBuilder> build, IAssetProvider<FontSet>? font, float fontSize)
    {
        var row = panel.AddSlot(name);
        row.AttachComponent<RectTransform>();
        var le = row.AttachComponent<LayoutElement>();
        le.MinHeight.Value = height;
        le.PreferredHeight.Value = height;
        var b = new UIBuilder(row);
        b.Font(font).FontSize(fontSize);
        build(b);
    }

    private void OpenNewFolderDialog()
    {
        if (_newFolderSlot == null) return;
        if (_currentPath.Length == 0)
        {
            Say(PickDrive.Resolve(), DashTheme.Warning);
            return;
        }
        _newFolderActive = true;
        _newFolderName = string.Empty;
        if (_newFolderErrorText != null) _newFolderErrorText.Content.Value = string.Empty;
        UpdateNewFolderUI();
        _newFolderSlot.ActiveSelf.Value = true;
    }

    private void CloseNewFolderDialog()
    {
        _newFolderActive = false;
        _newFolderName = string.Empty;
        if (_newFolderSlot != null) _newFolderSlot.ActiveSelf.Value = false;
    }

    private void ConfirmNewFolder()
    {
        if (!IsExecutionAllowed || _newFolderBusy) return;
        var name = _newFolderName.Trim();
        if (string.IsNullOrWhiteSpace(name)) { ShowNewFolderError(NameEmpty.Resolve()); return; }
        if (name.Length > 255) { ShowNewFolderError(NameLong.Resolve()); return; }
        foreach (var ch in Path.GetInvalidFileNameChars())
        {
            if (name.IndexOf(ch) >= 0) { ShowNewFolderError(NameBad.Resolve()); return; }
        }

        _newFolderBusy = true;
        var fullPath = JoinPath(_currentPath, name);
        _ = Task.Run(async () =>
        {
            var made = await BlockingCall.Run(PathInput.RootOf(fullPath), FileSources.AnswerTimeout, () =>
            {
                if (Directory.Exists(fullPath))
                    return false;
                Directory.CreateDirectory(fullPath);
                return true;
            }).ConfigureAwait(false);
            _fromWorkers.Enqueue(() =>
            {
                _newFolderBusy = false;
                if (!made.Answered)
                    ShowNewFolderError(Silent.WithArgs(_currentPath).Resolve());
                else if (made.Error != null)
                    ShowNewFolderError(made.Error.Message);
                else if (!made.Value)
                    ShowNewFolderError(NameTaken.Resolve());
                else
                {
                    CloseNewFolderDialog();
                    Refresh();
                }
            });
        });
    }

    private void ShowNewFolderError(string msg)
    {
        if (_newFolderErrorText != null) _newFolderErrorText.Content.Value = msg;
    }

    private void UpdateNewFolderUI()
    {
        if (_newFolderNameText == null) return;
        if (_newFolderName.Length == 0)
        {
            _newFolderNameText.Content.Value = NewFolderHint.Resolve();
            _newFolderNameText.Color.Value = TextDim;
        }
        else
        {
            _newFolderNameText.Content.Value = _newFolderName;
            _newFolderNameText.Color.Value = TextPrimary;
        }
    }

    public bool HasFieldFocus => _newFolderActive || _searchFocused;
    public string SearchText => _search;
    public string? CopyText => _newFolderActive ? _newFolderName : _searchFocused ? _search : null;
    public Lumora.Core.Input.KeyboardField FocusedField => _newFolderActive
        ? new Lumora.Core.Input.KeyboardField(2, Lumora.Core.Input.KeyboardFieldKind.Text, _newFolderNameText?.Slot, _newFolderName.Length, 0)
        : _searchFocused
            ? new Lumora.Core.Input.KeyboardField(1, Lumora.Core.Input.KeyboardFieldKind.Text, _searchWell?.Slot, _search.Length, 0)
            : default;

    private void SetSearchFocus(bool focused)
    {
        _searchFocused = focused;
        if (_searchWell != null && !_searchWell.IsDestroyed)
            _searchWell.BorderTint.Value = focused ? DashTheme.Accent : RowBorder;
    }

    public void ReleaseFieldFocus()
    {
        SetSearchFocus(false);
        if (_newFolderActive)
            CloseNewFolderDialog();
    }

    public bool ConsumeChar(char c)
    {
        if (!HasFieldFocus) return false;
        if (char.IsControl(c)) return true;
        if (!_newFolderActive) { SetSearch(_search + c); return true; }
        _newFolderName += c;
        UpdateNewFolderUI();
        return true;
    }

    public bool ConsumeBackspace()
    {
        if (!HasFieldFocus) return false;
        if (!_newFolderActive)
        {
            if (_search.Length > 0) SetSearch(Lumora.Core.Input.TextElements.RemoveLast(_search));
            return true;
        }
        if (_newFolderName.Length > 0)
            _newFolderName = Lumora.Core.Input.TextElements.RemoveLast(_newFolderName);
        UpdateNewFolderUI();
        return true;
    }

    public bool ConsumeEnter()
    {
        if (_newFolderActive)
        {
            ConfirmNewFolder();
            return true;
        }
        if (!_searchFocused) return false;
        SetSearchFocus(false);
        return true;
    }

    public bool ConsumeEscape()
    {
        if (_newFolderActive)
        {
            CloseNewFolderDialog();
            return true;
        }
        if (!_searchFocused) return false;
        SetSearchFocus(false);
        return true;
    }

    private static color Highlight(in color c)
    {
        return new color(
            c.r + (1f - c.r) * 0.35f,
            c.g + (1f - c.g) * 0.35f,
            c.b + (1f - c.b) * 0.35f,
            c.a + (1f - c.a) * 0.55f);
    }
}
