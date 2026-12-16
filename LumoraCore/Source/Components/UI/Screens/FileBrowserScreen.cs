// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Components.Files;
using Lumora.Core.Components.Import;
using Lumora.Core.Components.Interaction;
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
public sealed partial class FileBrowserScreen : DashboardScreen, IDashboardKeyInput
{
    private const int MaxColumns = 12;
    private const float MinCardWidth = 112f;
    // picture on top with up to three lines of name under it
    private const float CardHeight = 106f;
    private const float ArtHeight = 52f;
    private const float CardSpacing = 8f;
    private const float FootGap = 10f;
    // extra rows above/below the viewport so a fast scroll doesn't flash a blank row before recycle catches up
    // higher = smoother but more live draw surfaces -xlinka
    private const int BufferRows = 2;
    private const double PlacesEverySeconds = 10.0;
    private const double HeldCheckEverySeconds = 0.4;
    private const double WaitShowsAfter = 0.3;
    private const string LastFolderKey = "Files.LastFolder";

    private const float LaidOutViewportFloor = 100f;

    private const double DoublePressSeconds = 0.45;

    private static readonly LocaleText PressHint = "Files.Browser.Hint".AsLocale("Press to select. Press twice to open a folder or import a file.");
    private static readonly LocaleText UpLabel = "Files.Browser.Up".AsLocale("Up");
    private static readonly LocaleText DrivesLabel = "Files.Browser.Drives".AsLocale("Drives");
    private static readonly LocaleText RefreshLabel = "Files.Browser.Refresh".AsLocale("Refresh");
    private static readonly LocaleText NewFolderLabel = "Files.Browser.NewFolder".AsLocale("New folder");
    private static readonly LocaleText OpenFolderLabel = "Files.Browser.OpenFolder".AsLocale("Open folder");
    private static readonly LocaleText OpenFolderTip = "Files.Browser.OpenFolder.Tip".AsLocale("Puts this folder in front of you in the world");
    private static readonly LocaleText RawLabel = "Files.Browser.Raw".AsLocale("As raw file");
    private static readonly LocaleText RawTip = "Files.Browser.Raw.Tip".AsLocale("Brings the picked file in as it is, nothing is opened or converted");
    private static readonly LocaleText SaveHereLabel = "Files.Browser.SaveHere".AsLocale("Save here");
    private static readonly LocaleText SearchHint = "Files.Browser.Search".AsLocale("Type to search");
    private static readonly LocaleText PathHint = "Files.Browser.PathHint".AsLocale("Type or paste a folder path");
    private static readonly LocaleText FoldersHeading = "Files.Browser.Folders".AsLocale("Folders");
    private static readonly LocaleText DrivesHeading = "Files.Browser.DrivesHeading".AsLocale("Drives");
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
    private Text? _statusLabel;
    private Text? _searchLabel;
    private Text? _waitLabel;
    private Slot? _waitSlot;
    private Slot? _contentSlot;
    private RectTransform? _contentRect;
    private Dashboard? _dashboard;

    private ScrollRect? _scroll;
    private RectTransform? _viewportRect;
    private bool _searchFocused;
    private RoundedPanel? _searchWell;
    private DashScrollbar? _bar;
    private Slot? _hover;
    private readonly List<Entry> _entries = new();
    private readonly List<Entry> _filtered = new();

    private readonly List<CardView> _pool = new();
    private int _boundFirstRow = -1;
    private int _boundRows = -1;
    private float _lastCardW = -1f;
    private int _columns = MaxColumns;
    private IAssetProvider<FontSet>? _font;

    private FolderListing? _pending;
    private string? _pendingSelect;
    private bool _pendingTyped;
    private bool _pendingCommitted;
    private bool _startingUp;
    private string? _landingNote;
    private readonly ConcurrentQueue<Action> _fromWorkers = new();

    private double _heldAge;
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
    // Path/IsDirectory are read back by the click handler and the selection -xlinka
    private sealed class CardView
    {
        public Slot Slot = null!;
        public RectTransform Rect = null!;
        public RoundedPanel Plate = null!;
        public Text Label = null!;
        public Image Art = null!;
        public Slot BadgeSlot = null!;
        public RoundedPanel Badge = null!;
        public Text BadgeLabel = null!;
        public string Name = string.Empty;
        public string Path = string.Empty;
        public bool IsDirectory;
        public long Size;
        public FilePlace? Place;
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
        if (Dashboard.Of(Slot) is not { } dash)
            return;
        _dashboard = dash;
        _font = dash.Font.Target;
        BuildLook(dash, builder.Current);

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
        if (_accessStrip is { IsDestroyed: false })
            ListingStyle.SetActive(_accessStrip, show);
        if (show && _accessText != null)
            LocaleTextRegistry.Bind(_accessText, state == StorageAccessState.Blocked ? AccessBlocked : AccessRefused);
        if (allowed)
            Refresh();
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
        if (_pathPanel is { IsDestroyed: false })
            SettingsUI.SetPaint(_pathPanel, DashTheme.Field, wrong ? DashTheme.Negative : BigPaint.CardRim);
    }

    private void Say(string text, in color tint)
    {
        if (_statusLabel == null)
            return;
        ListingStyle.SetText(_statusLabel, text);
        ListingStyle.SetTextColor(_statusLabel, tint);
    }

    private void GoTo(string path, bool serverOnly, string? select = null, bool typed = false)
    {
        _pending?.Abandon();
        _pendingSelect = select;
        _pendingTyped = typed;
        _pendingCommitted = false;
        Say(string.Empty, DashTheme.TextDim);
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
        Say(PressHint.Resolve(), DashTheme.TextDim);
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
            Say(SoFar.WithArgs(_entries.Count.ToString("N0")).Resolve(), DashTheme.TextDim);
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
        _bar?.Refresh();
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
            Say(job.ServerOnly ? NoShares.WithArgs(job.Path).Resolve() : Empty.Resolve(), DashTheme.TextDim);
        else
            Say(PressHint.Resolve(), DashTheme.TextDim);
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
            ListingStyle.SetText(_searchLabel, text.Length > 0 ? text : _hinted ? SearchHint.Resolve() : string.Empty);
            SettingsUI.SetOffsets(SettingsUI.Rect(_searchLabel.Slot), new float2(32f, 0f), new float2(text.Length > 0 ? -30f : -8f, 0f));
            ListingStyle.SetTextColor(_searchLabel, text.Length == 0 ? DashTheme.TextMuted : DashTheme.Text);
        }
        if (_searchClear != null)
            ListingStyle.SetActive(_searchClear, text.Length > 0);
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

    }

    // sized to the FULL list so the scroll range is right, only on-screen cards are built
    private void FitContentHeight()
    {
        int rows = (_filtered.Count + _columns - 1) / _columns;
        if (rows < 1) rows = 1;
        SetContentHeight(rows * CardHeight + (rows - 1) * CardSpacing + FootGap);
    }

    private void SetContentHeight(float height)
    {
        if (_contentRect == null) return;
        SettingsUI.SetOffsets(_contentRect, new float2(0f, -height), float2.Zero);
        _scroll?.SetContentExtent(height);
        _contentHeight = height;
        _bar?.RefreshAt(_gridHeight, height);
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (!IsExecutionAllowed)
            return;
        Lay();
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

        int cols = System.Math.Clamp((int)MathF.Floor((contentW + CardSpacing) / (MinCardWidth + CardSpacing)), 1, MaxColumns);
        if (cols != _columns)
        {
            _columns = cols;
            FitContentHeight();
            force = true;
        }
        float rowStride = CardHeight + CardSpacing;
        int visibleRows = (int)MathF.Ceiling(viewportH / rowStride) + BufferRows;
        // a taller window binds more rows from the same scroll spot
        if (visibleRows != _boundRows)
        {
            _boundRows = visibleRows;
            force = true;
        }
        int poolCount = System.Math.Max(1, visibleRows * cols);
        EnsurePool(poolCount);

        float cardW = (contentW - (cols - 1) * CardSpacing) / cols;
        if (cardW <= 0f)
            return;

        // width change moves every card, full re-bind
        if (MathF.Abs(cardW - _lastCardW) > 0.5f)
        {
            force = true;
            _lastCardW = cardW;
        }

        float scrollY = _scroll.AbsolutePosition.y;
        int firstRow = (int)MathF.Floor(scrollY / rowStride);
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
                ShowHover(card, false);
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
            card.Plate = SettingsUI.Panel(slot, BigPaint.Card, BigPaint.CardRim, DashTheme.RadiusCard);

            var top = new float2(0.5f, 1f);
            const float middle = 4f + ArtHeight * 0.5f;
            card.Art = SettingsUI.Child(slot, "Art", top, top, new float2(-17f, -(middle + 17f)), new float2(17f, -(middle - 17f))).AttachComponent<Image>();
            card.Art.PreserveAspect.Value = true;
            card.Art.HitTarget.Value = false;

            card.BadgeSlot = SettingsUI.Child(slot, "Badge", top, top, new float2(-25f, -(middle + 14f)), new float2(25f, -(middle - 14f)));
            card.Badge = SettingsUI.Panel(card.BadgeSlot, DashTheme.Surface, BigPaint.CardRim, DashTheme.RadiusControl);
            card.BadgeLabel = SettingsUI.Label(card.BadgeSlot, "Text", _dashboard?.FontSemibold.Target ?? _font, DashTheme.FontLabel, DashTheme.Text,
                TextHorizontalAlignment.Center, float2.Zero, float2.One, new float2(3f, 0f), new float2(-3f, 0f)).Shrinks();

            card.Label = SettingsUI.Label(slot, "Name", _font, DashTheme.FontLabel, DashTheme.Text, TextHorizontalAlignment.Center,
                float2.Zero, float2.One, new float2(7f, 4f), new float2(-7f, -(ArtHeight + 3f)));
            card.Label.WordWrap.Value = true;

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
            btn.HoverEntered += _ => ShowHover(captured, true);
            btn.HoverExited += _ => ShowHover(captured, false);

            _pool.Add(card);
        }
    }

    private CardView? _hovered;

    private void ShowHover(CardView card, bool over)
    {
        if (_hover == null || _hover.IsDestroyed || !over && !ReferenceEquals(_hovered, card))
            return;
        _hovered = over ? card : null;
        if (over)
            SettingsUI.SetOffsets(SettingsUI.Rect(_hover), card.Rect.OffsetMin.Value, card.Rect.OffsetMax.Value);
        ListingStyle.SetActive(_hover, over);
    }

    private void BindCard(CardView card, in Entry entry, int entryIndex, int row, int col, float cardW)
    {
        card.EntryIndex = entryIndex;
        card.Name = entry.Name;
        card.Path = entry.Place?.Path ?? JoinPath(_currentPath, entry.Name);
        card.IsDirectory = entry.IsDirectory;
        card.Size = entry.Size;
        card.Place = entry.Place;
        PaintCard(card);

        bool dead = entry.Place is { State: PlaceState.Unavailable };
        ListingStyle.SetText(card.Label, dead ? DriveUnavailable.WithArgs(entry.Name).Resolve() : entry.Name);
        ListingStyle.SetActive(card.Art.Slot, entry.IsDirectory);
        ListingStyle.SetActive(card.BadgeSlot, !entry.IsDirectory);
        if (entry.IsDirectory)
        {
            var icon = _dashboard?.IconProvider(entry.Place is { } place ? IconOf(place) : "files");
            if (!ReferenceEquals(card.Art.Texture.Target, icon))
                card.Art.Texture.Target = icon!;
            SettingsUI.SetTint(card.Art, dead ? DashTheme.TextMuted : Hue);
        }
        else
        {
            var tint = FileTints.For(entry.Name);
            SettingsUI.SetPaint(card.Badge, tint is { } hue ? BigPaint.Soft(hue.ToLinear()) : DashTheme.Surface,
                tint is { } rim ? BigPaint.Mix(DashTheme.Panel, rim.ToLinear(), 0.4f) : BigPaint.CardRim);
            ListingStyle.SetText(card.BadgeLabel, FileNames.Badge(entry.Name));
            ListingStyle.SetTextColor(card.BadgeLabel, tint?.ToLinear() ?? DashTheme.TextDim);
        }

        float x = col * (cardW + CardSpacing);
        float y = row * (CardHeight + CardSpacing);
        SettingsUI.SetOffsets(card.Rect, new float2(x, -(y + CardHeight)), new float2(x + cardW, -y));

        if (!card.Active)
        {
            card.Slot.ActiveSelf.Value = true;
            card.Active = true;
        }
        if (ReferenceEquals(_hovered, card))
            ShowHover(card, true);
    }

    private void PaintCard(CardView card)
    {
        bool picked = card.Name == _selectedName;
        SettingsUI.SetPaint(card.Plate, picked ? BigPaint.On(Hue) : BigPaint.Card, picked ? BigPaint.OnRim(Hue) : BigPaint.CardRim);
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
            float y = row * (CardHeight + CardSpacing);
            _scroll.AbsolutePosition = new float2(0f, y);
            RelayoutVirtual(force: true);
            _bar?.Refresh();
            return;
        }
    }

    private void Select(CardView card)
    {
        _selectedName = card.Name;
        foreach (var other in _pool)
        {
            if (other.Active)
                PaintCard(other);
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
            Say(line, DashTheme.Text);
            return;
        }
        if (entry.IsDirectory)
        {
            Say(FolderPressAgain.WithArgs(entry.Name).Resolve(), DashTheme.Text);
            return;
        }
        Say($"{entry.Name}  ·  {FileNames.FormatBytes(entry.Size)}", DashTheme.Text);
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
        _saveHereButton?.SetShown(file != null);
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
            SettingsUI.SetPaint(_searchWell, DashTheme.Field, focused ? DashTheme.Accent : BigPaint.CardRim);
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
}
