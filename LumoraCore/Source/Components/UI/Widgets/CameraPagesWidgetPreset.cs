// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Audio.Wasapi;
using Lumora.Core.Audio;
using Lumora.Core.Components.Twitch;
using Lumora.Core.Math;
using Lumora.Core.Photos;
using Lumora.Core.Twitch;

namespace Lumora.Core.Components.UI;

// anchors and users live in the FOCUSED world, copy out before use and write through its own update -xlinka
[ComponentCategory("Hidden")]
public sealed class CameraPagesWidgetPreset : DirectorWidgetPreset
{
    private const int SettingsPage = 0;
    private const int PositionPage = 1;
    private const int AnchorsPage = 2;
    private const int UsersPage = 3;
    private const int StreamPage = 4;
    private const int ChatPage = 5;

    private static readonly string[] PageNames = { "Settings", "Position", "Anchors", "Users", "Stream", "Chat" };

    private static readonly Localization.LocaleText[] PageLabels =
    {
        CameraWidgetLocale.PageSettings, CameraWidgetLocale.PagePosition, CameraWidgetLocale.PageAnchors,
        CameraWidgetLocale.PageUsers, CameraWidgetLocale.PageStream, CameraWidgetLocale.PageChat,
    };

    public static IReadOnlyList<Localization.LocaleText> PageTitles => PageLabels;

    private const float TabsTop = 10f;
    private const float TabsHeight = 28f;
    private const float PagesTop = 46f;
    private const float LabelShare = 0.3f;

    private const float AnchorRowHeight = 30f;
    private const float UserRowHeight = 60f;
    private const float OperatorWidth = 72f;
    private const float FrameWidth = 62f;
    private const float HearWidth = 104f;
    private const float GroupWidth = 104f;
    private const float PercentWidth = 36f;

    private const float SoundHeight = 52f;
    private const float ObsCheckSeconds = 5f;

    private const int ChatLines = 12;
    private const float ChatLinePitch = 24f;
    private const float ChatLineHeight = 22f;
    private const float PanelHeightMeters = 0.55f;
    private const float PanelDistance = 0.7f;

    private static readonly PhotoShape[] TriggerShapes = { PhotoShape.Flat, PhotoShape.Stereo, PhotoShape.Panorama, PhotoShape.Object };
    private static readonly string[] TriggerNames = { "Photo", "Stereo", "360", "Object" };

    private static readonly Localization.LocaleText[] TriggerLabels =
        { CameraWidgetLocale.Photo, CameraWidgetLocale.Stereo, "360", CameraWidgetLocale.Object };

    private readonly Slot?[] _pages = new Slot?[PageNames.Length];
    private readonly SettingsChip?[] _tabs = new SettingsChip?[PageNames.Length];
    private int _page;

    // ANCHORS
    private readonly ListingItemSource _anchorItems = new();
    private readonly List<CameraAnchor> _anchorScratch = new();
    private readonly List<CameraRoute> _routeScratch = new();
    private ListingView? _anchorView;
    private Slot? _noAnchors;
    private Slot? _release;
    private string _anchorSignature = string.Empty;

    // USERS
    private readonly ListingItemSource _userItems = new();
    private readonly List<User> _userScratch = new();
    private ListingView? _userView;
    private Slot? _noWorld;
    private string _userSignature = string.Empty;

    // STREAM
    private Slot? _offline;
    private Slot? _online;
    private TextInput? _address;
    private TextInput? _password;
    private SettingsChip? _connect;
    private Text? _obsError;
    private Text? _obsState;
    private SettingsChip? _streamButton;
    private SettingsChip? _recordButton;
    private SettingsChip? _soundChip;
    private IReadOnlyList<AudioOutputEndpoint> _outputs = Array.Empty<AudioOutputEndpoint>();
    private bool _outputsRead;
    private string _obsNote = string.Empty;
    private float _obsClock = ObsCheckSeconds;
    private volatile string? _obsPath;
    private volatile bool _obsRunning;
    private volatile bool _obsChecking;

    // CHAT
    private readonly Text?[] _chatLines = new Text?[ChatLines];
    private readonly StringBuilder _line = new(256);
    private Text? _chatStatus;
    private Text? _chatNote;
    private volatile string _chatNoteText = string.Empty;
    private TwitchChat? _shownChat;
    private int _shownCount = -1;
    private string _shownLast = string.Empty;
    private Slot? _popped;

    public CameraPagesWidgetPreset()
    {
        MinSize.Value = new float2(340f, 470f);
        PreferredSize.Value = new float2(380f, 500f);
        MaxSize.Value = new float2(700f, 760f);
    }

    protected override void Build(Widget widget, Slot root)
    {
        var tabs = Row(root, "Tabs", TabsTop, TabsHeight, Inset, Inset);
        for (int i = 0; i < PageNames.Length; i++)
        {
            int index = i;
            _tabs[i] = FreeChip(Cell(tabs, PageNames[i], i, PageNames.Length), PageLabels[i], () => ShowPage(index), painted: true);
        }

        var area = SettingsUI.Fill(root, "Pages", Inset, Inset, Inset, PagesTop);
        for (int i = 0; i < PageNames.Length; i++)
            _pages[i] = SettingsUI.Fill(area, PageNames[i]);

        BuildSettings(_pages[SettingsPage]!);
        BuildPosition(_pages[PositionPage]!);
        BuildAnchors(_pages[AnchorsPage]!);
        BuildUsers(_pages[UsersPage]!);
        BuildStream(_pages[StreamPage]!);
        BuildChat(_pages[ChatPage]!);

        for (int i = 0; i < _pages.Length; i++)
            SetActive(_pages[i], i == _page);
        Settle();
    }

    public int CurrentPage => _page;

    public void ShowPage(int index)
    {
        if (index < 0 || index >= _pages.Length)
            return;
        _page = index;
        for (int i = 0; i < _pages.Length; i++)
            Show(_pages[i], i == index);
        if (index == StreamPage)
        {
            _outputsRead = false;
            _obsClock = ObsCheckSeconds;
        }
        MarkChanged();
    }

    protected override void Refresh()
    {
        base.Refresh();
        for (int i = 0; i < _tabs.Length; i++)
        {
            if (_tabs[i] is { } tab)
                PaintChip(tab, i == _page, true);
        }
        switch (_page)
        {
            case AnchorsPage:
                RefreshAnchors();
                break;
            case UsersPage:
                RefreshUsers();
                break;
            case StreamPage:
                RefreshStream();
                break;
            case ChatPage:
                RefreshChat();
                break;
        }
    }

    protected override void Tick(float delta)
    {
        if (_page != StreamPage || !OperatingSystem.IsWindows() || (Director?.Obs.IsConnected ?? true))
            return;
        _obsClock += delta;
        if (_obsClock < ObsCheckSeconds || _obsChecking)
            return;
        _obsClock = 0f;
        CheckObs();
    }

    private static float Top(int row) => row * LinePitch;

    // SETTINGS

    private void BuildSettings(Slot page)
    {
        int row = 0;
        SwitchRow(page, "Operate", CameraWidgetLocale.AnyoneOperates, Top(row++), d => d.AnyoneCanOperate, (d, v) => d.AnyoneCanOperate = v);
        SwitchRow(page, "Everyone", CameraWidgetLocale.DrawForEveryone, Top(row++), d => d.RenderForEveryone, (d, v) => d.RenderForEveryone = v);
        SwitchRow(page, "Interface", CameraWidgetLocale.FilmInterface, Top(row++), d => d.PrivateUI, (d, v) => d.PrivateUI = v);
        SwitchRow(page, "PhotosInWorld", CameraWidgetLocale.PhotosInWorld, Top(row++), d => d.SpawnPhotosInWorld, (d, v) => d.SpawnPhotosInWorld = v);
        SwitchRow(page, "Flip", CameraWidgetLocale.FlipPreview, Top(row++), d => d.FlipPreview, (d, v) => d.FlipPreview = v);
        SwitchRow(page, "Voice", CameraWidgetLocale.VoiceOnStream, Top(row++), d => d.OwnVoiceOnStream, (d, v) => d.OwnVoiceOnStream = v);

        var trigger = Row(page, "Trigger", Top(row++), LineHeight, 0f, 0f);
        RowLabel(trigger, CameraWidgetLocale.CameraTrigger, LabelShare);
        for (int i = 0; i < TriggerShapes.Length; i++)
        {
            var shape = TriggerShapes[i];
            Chip(Cell(trigger, TriggerNames[i], i, TriggerShapes.Length, LabelShare), TriggerLabels[i],
                d => d.HandShape = shape, lit: d => d.HandShape == shape);
        }

        SliderRow(page, "GroupSize", CameraWidgetLocale.GroupSize, Top(row++), 0.5f, 10f, d => d.GroupRadius, (d, v) => d.GroupRadius = v, v => $"{v:0.0} m");
        SliderRow(page, "GroupMargin", CameraWidgetLocale.GroupMargin, Top(row++), 0.1f, 2f, d => d.GroupMargin, (d, v) => d.GroupMargin = v, v => $"{v:0.00} m");
        SliderRow(page, "PositionEase", CameraWidgetLocale.PositionEase, Top(row++), 0.5f, 6f, d => d.PositionSpeed, (d, v) => d.PositionSpeed = v, v => $"{v:0.0}");
        SliderRow(page, "TurnEase", CameraWidgetLocale.TurnEase, Top(row++), 0.1f, 2f, d => d.AngleSpeed, (d, v) => d.AngleSpeed = v, v => $"{v:0.00}");
        SliderRow(page, "FramingEase", CameraWidgetLocale.FramingEase, Top(row), 1f, 20f, d => d.FramingSpeed, (d, v) => d.FramingSpeed = v, v => $"{v:0.0}");
    }

    // POSITION

    private void BuildPosition(Slot page)
    {
        NumberRow(page, "Fov", CameraWidgetLocale.FieldOfView, Top(0), d => d.FieldOfView, (d, v) => d.FieldOfView = v, "0.0");
        NumberRow(page, "Angle", CameraWidgetLocale.Angle, Top(1), d => d.Orbit, (d, v) => d.Orbit = v, "0", -180f, 180f);
        NumberRow(page, "Distance", CameraWidgetLocale.Distance, Top(2), d => d.Distance, (d, v) => d.Distance = v, "0.00", 0.1f, 10f);
        NumberRow(page, "Height", CameraWidgetLocale.Height, Top(3), d => d.Height, (d, v) => d.Height = v, "0.00", -10f, 10f);
        NumberRow(page, "Pitch", CameraWidgetLocale.Pitch, Top(4), d => d.Pitch, (d, v) => d.Pitch = v, "0.0", -45f, 45f);
        NumberRow(page, "Roll", CameraWidgetLocale.Roll, Top(5), d => d.Roll, (d, v) => d.Roll = v, "0.0", -180f, 180f);
        NumberRow(page, "EyeOffset", CameraWidgetLocale.EyeOffset, Top(6), d => d.EyeOffset, (d, v) => d.EyeOffset = v, "0.000", -0.2f, 0.2f);

        Caption(page, "ResetCaption", CameraWidgetLocale.Reset, Top(7));
        var first = Row(page, "Resets", Top(7) + 24f, LineHeight, 0f, 0f);
        var second = Row(page, "MoreResets", Top(7) + 24f + LinePitch, LineHeight, 0f, 0f);
        Chip(Cell(first, "Fov", 0, 4), CameraWidgetLocale.ResetFov, d => d.FieldOfView = 60f);
        Chip(Cell(first, "Angle", 1, 4), CameraWidgetLocale.ResetAngle, d => d.Orbit = 0f);
        Chip(Cell(first, "Distance", 2, 4), CameraWidgetLocale.ResetDistance, d => d.Distance = 1.5f);
        Chip(Cell(first, "Height", 3, 4), CameraWidgetLocale.ResetHeight, d => d.Height = 0f);
        Chip(Cell(second, "Pitch", 0, 4), CameraWidgetLocale.ResetPitch, d => d.Pitch = 5f);
        Chip(Cell(second, "Roll", 1, 4), CameraWidgetLocale.ResetRoll, d => d.Roll = 0f);
        Chip(Cell(second, "Offset", 2, 4), CameraWidgetLocale.ResetOffset, d => d.EyeOffset = 0.02f);
    }

    // ANCHORS

    private void BuildAnchors(Slot page)
    {
        SwitchRow(page, "Glide", CameraWidgetLocale.Glide, Top(0), d => d.AnchorEase, (d, v) => d.AnchorEase = v);
        NumberRow(page, "Speed", CameraWidgetLocale.Speed, Top(1), d => d.AnchorSpeed, (d, v) => d.AnchorSpeed = v, "0.0", 0.1f, 20f);
        SwitchRow(page, "Steady", CameraWidgetLocale.SteadyGlide, Top(2), d => d.AnchorLinear, (d, v) => d.AnchorLinear = v);
        Caption(page, "ListCaption", CameraLocale.AnchorsAndRoutes, Top(3));

        float listTop = Top(3) + 24f;
        float listBottom = LineHeight + 8f;
        var list = SettingsUI.Fill(page, "List", 0f, listBottom, 0f, listTop);
        var templates = new ListingTemplateMapper { DefaultHeight = AnchorRowHeight };
        templates.MapKind("anchor", new AnchorTemplate(this));
        templates.MapKind("route", new AnchorTemplate(this));
        _anchorView = ListingView.Attach(list, ListStyle(AnchorRowHeight), templates, _anchorItems);

        _noAnchors = SettingsUI.Fill(page, "None", 0f, listBottom, 0f, listTop);
        LocaleTextRegistry.Bind(Label(_noAnchors, "Text", string.Empty, DashTheme.FontSmall, DashTheme.TextMuted,
            TextHorizontalAlignment.Center, float2.Zero, float2.One, float2.Zero, float2.Zero), CameraWidgetLocale.NoAnchors);

        // a route runs through every listed anchor in list order
        var bottom = SettingsUI.Child(page, "Bottom", float2.Zero, new float2(1f, 0f), float2.Zero, new float2(0f, LineHeight));
        Chip(Cell(bottom, "NewRoute", 0, 2), CameraLocale.NewRoute, d => d.CreateRoute(),
            live: _ => _anchorScratch.Count >= 2);
        _release = Cell(bottom, "Release", 1, 2);
        Chip(_release, CameraWidgetLocale.Release, d => d.Release());
    }

    private ListingStyle ListStyle(float rowHeight) => new()
    {
        Font = BodyFont,
        Accent = DashTheme.Accent,
        RowHeight = rowHeight,
        RowSpacing = 4f,
    };

    private void RefreshAnchors()
    {
        var world = FocusedWorld;
        _anchorScratch.Clear();
        try
        {
            foreach (var anchor in CameraAnchor.InWorld(world))
            {
                if (anchor != null && !anchor.IsDestroyed)
                    _anchorScratch.Add(anchor);
            }
            _routeScratch.Clear();
            foreach (var route in CameraRoute.InWorld(world))
            {
                if (route != null && !route.IsDestroyed)
                    _routeScratch.Add(route);
            }
        }
        catch (InvalidOperationException)
        {
            // list changed mid-read, next poll retries
            return;
        }
        _anchorScratch.Sort((a, b) => a.ReferenceID.CompareTo(b.ReferenceID));
        _routeScratch.Sort((a, b) => a.ReferenceID.CompareTo(b.ReferenceID));

        var signature = new StringBuilder();
        signature.Append(world?.GetHashCode() ?? 0);
        foreach (var anchor in _anchorScratch)
            signature.Append(':').Append((ulong)anchor.ReferenceID).Append('=').Append(anchor.Slot?.SlotName.Value);
        foreach (var route in _routeScratch)
            signature.Append('|').Append((ulong)route.ReferenceID).Append('=').Append(route.StopCount).Append('/').Append(route.Duration.Value);
        string key = signature.ToString();
        if (!string.Equals(key, _anchorSignature, StringComparison.Ordinal))
        {
            _anchorSignature = key;
            _anchorItems.ClearAll();
            for (int i = 0; i < _anchorScratch.Count; i++)
            {
                var anchor = _anchorScratch[i];
                _anchorItems.AddRoot(new ListingCustom("anchor." + (ulong)anchor.ReferenceID, "anchor",
                    $"{i + 1}: {anchor.Slot?.SlotName.Value ?? CameraWidgetLocale.Anchor.Resolve()}")
                {
                    Tag = anchor,
                });
            }
            foreach (var route in _routeScratch)
            {
                _anchorItems.AddRoot(new ListingCustom("route." + (ulong)route.ReferenceID, "route",
                    CameraLocale.RouteRow.WithArgs(route.StopCount, route.Duration.Value.ToString("0.#")).Resolve())
                {
                    Tag = route,
                });
            }
        }
        _anchorView?.RefreshValues();
        Show(_noAnchors, _anchorScratch.Count == 0 && _routeScratch.Count == 0);
        Show(_release, Director?.Anchor != null || Director?.Route != null);
    }

    private ListingRow BuildAnchorRow(Slot row)
    {
        LiftRow(row);
        var host = SettingsUI.Fill(row, "Chip");
        var chip = SettingsChip.Build(host, SemiboldFont, DashTheme.FontSmall, DashTheme.RadiusControl);
        var listingRow = new AnchorRow { Owner = this, Chip = chip };
        chip.Button.Clicked += (_, _) =>
        {
            if (listingRow.Item?.Tag is CameraAnchor anchor && !anchor.IsDestroyed)
            {
                Director?.UseAnchor(anchor);
                MarkChanged();
            }
            else if (listingRow.Item?.Tag is CameraRoute route && !route.IsDestroyed)
            {
                Director?.PlayRoute(route);
                MarkChanged();
            }
        };
        return listingRow;
    }

    private void BindAnchor(AnchorRow row, ListingItem item)
    {
        ListingStyle.SetText(row.Chip.Text, item.Label);
        var director = Director;
        if (item.Tag is CameraRoute route)
        {
            bool playing = !route.IsDestroyed && director != null && ReferenceEquals(director.Route, route);
            PaintChip(row.Chip, playing, !route.IsDestroyed, playing ? DashTheme.Positive : null);
            row.Chip.SetInteractable(!route.IsDestroyed && !Editing);
            return;
        }
        var anchor = item.Tag as CameraAnchor;
        bool here = anchor != null && !anchor.IsDestroyed;
        bool current = here && director != null && ReferenceEquals(director.Anchor, anchor);
        // one camera per anchor, another camera sitting on it keeps it
        var user = here ? anchor!.User : null;
        bool free = here && (user == null || user.IsMine);
        PaintChip(row.Chip, current, free, current ? DashTheme.Positive : null);
        row.Chip.SetInteractable(free && !Editing);
    }

    // USERS

    private void BuildUsers(Slot page)
    {
        var list = SettingsUI.Fill(page, "List");
        var templates = new ListingTemplateMapper { DefaultHeight = UserRowHeight };
        templates.MapKind("user", new UserTemplate(this));
        _userView = ListingView.Attach(list, ListStyle(UserRowHeight), templates, _userItems);

        _noWorld = SettingsUI.Fill(page, "NoWorld");
        LocaleTextRegistry.Bind(Label(_noWorld, "Text", string.Empty, DashTheme.FontSmall, DashTheme.TextMuted,
            TextHorizontalAlignment.Center, float2.Zero, float2.One, float2.Zero, float2.Zero), CameraWidgetLocale.NoWorld);
    }

    private void RefreshUsers()
    {
        var world = FocusedWorld;
        _userScratch.Clear();
        if (world != null)
        {
            try
            {
                foreach (var user in world.GetAllUsers())
                {
                    if (user != null && !user.IsDestroyed)
                        _userScratch.Add(user);
                }
            }
            catch (InvalidOperationException)
            {
                return;
            }
        }

        var signature = new StringBuilder();
        signature.Append(world?.GetHashCode() ?? 0);
        foreach (var user in _userScratch)
            signature.Append(':').Append((ulong)user.ReferenceID).Append('=').Append(user.UserName.Value);
        string key = signature.ToString();
        if (!string.Equals(key, _userSignature, StringComparison.Ordinal))
        {
            _userSignature = key;
            _userItems.ClearAll();
            foreach (var user in _userScratch)
            {
                _userItems.AddRoot(new ListingCustom("user." + (ulong)user.ReferenceID, "user", SessionPermissionsPanel.DisplayName(user))
                {
                    Tag = user,
                });
            }
        }
        _userView?.RefreshValues();
        Show(_noWorld, world == null);
    }

    private ListingRow BuildUserRow(Slot row)
    {
        LiftRow(row);
        SettingsUI.Panel(row, DashTheme.Field, DashTheme.Outline, DashTheme.RadiusControl);
        var listingRow = new UserRow { Owner = this };

        var top = SettingsUI.Child(row, "Top", new float2(0f, 1f), new float2(1f, 1f), new float2(8f, -30f), new float2(-8f, -6f));
        listingRow.Name = Label(top, "Name", string.Empty, DashTheme.FontSmall, DashTheme.Text, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, float2.Zero, new float2(-(OperatorWidth + FrameWidth + 2f * CellGap), 0f), SemiboldFont);
        listingRow.Name.AutoSizeHorizontal.Value = true;
        listingRow.Name.AutoSizeFloor.Value = 10f;
        listingRow.NameLink = ProfileLink.On(listingRow.Name);
        listingRow.Operator = RowChip(SettingsUI.Child(top, "Operator", new float2(1f, 0f), float2.One,
            new float2(-(OperatorWidth + CellGap + FrameWidth), 0f), new float2(-(FrameWidth + CellGap), 0f)), listingRow,
            user =>
            {
                if (!user.IsLocal)
                    Director?.ToggleOperator(user);
            });
        listingRow.Frame = RowChip(SettingsUI.Child(top, "Frame", new float2(1f, 0f), float2.One, new float2(-FrameWidth, 0f), float2.Zero),
            listingRow, user => Director?.Frame(user));

        var bottom = SettingsUI.Child(row, "Bottom", float2.Zero, new float2(1f, 0f), new float2(8f, 6f), new float2(-8f, 30f));
        listingRow.HearHost = SettingsUI.Child(bottom, "Hear", float2.Zero, new float2(0f, 1f), float2.Zero, new float2(HearWidth, 0f));
        listingRow.Hear = RowChip(listingRow.HearHost, listingRow, Hear);
        listingRow.Group = RowChip(SettingsUI.Child(bottom, "Group", new float2(1f, 0f), float2.One, new float2(-GroupWidth, 0f), float2.Zero),
            listingRow, user =>
            {
                var director = Director;
                director?.SetGroup(user, NextGroup(director.GroupOf(user)));
            });
        listingRow.Percent = Label(bottom, "Percent", string.Empty, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Right,
            new float2(1f, 0f), float2.One, new float2(-(GroupWidth + CellGap + PercentWidth), 0f), new float2(-(GroupWidth + CellGap), 0f));
        listingRow.VolumeHost = SettingsUI.Child(bottom, "Volume", float2.Zero, float2.One,
            new float2(HearWidth + CellGap, 0f), new float2(-(GroupWidth + CellGap + PercentWidth + 4f), 0f));

        var builder = new UIBuilder(listingRow.VolumeHost);
        builder.PushStyle();
        builder.ForegroundColor(DashTheme.Accent);
        var slider = builder.Slider(1f, 0f, User.MaxLocalVolume, null, DashTheme.Surface);
        builder.PopStyle();
        FillRect(SettingsUI.Rect(slider.Slot));
        var handle = slider.Slot.FindChild("HandleArea", recursive: false)
            ?.FindChild("Handle", recursive: false)?.GetComponent<ArcSegment>();
        if (handle != null)
            slider.AddStateTint(handle.Tint, DashTheme.OnAccent);
        // read the row's CURRENT user, rows are recycled down the whole list
        slider.ValueChanged += (_, value) =>
        {
            if (listingRow.Item?.Tag is not User user || user.IsDestroyed || user.IsLocal)
                return;
            SetVolume(user, value);
            ListingStyle.SetText(listingRow.Percent, Percent(value));
        };
        listingRow.Volume = slider;
        return listingRow;
    }

    // row and card chunks share a band, a row with as many surfaces ties the cards fill and can just vanish
    // separate band keeps rows above the card -xlinka
    private static void LiftRow(Slot row)
    {
        var chunk = row.GetComponent<DrawBatchRoot>();
        if (chunk != null)
            chunk.OverlayLevel = 1;
    }

    private SettingsChip RowChip(Slot host, ListingRow row, Action<User> press)
    {
        var chip = SettingsChip.Build(host, SemiboldFont, DashTheme.FontSmall, DashTheme.RadiusControl);
        chip.Button.Clicked += (_, _) =>
        {
            if (row.Item?.Tag is User user && !user.IsDestroyed)
            {
                press(user);
                MarkChanged();
            }
        };
        return chip;
    }

    private void BindUser(UserRow row, ListingItem item)
    {
        ListingStyle.SetText(row.Name, item.Label);
        var user = item.Tag as User;
        var director = Director;
        bool editing = Editing;
        row.NameLink.Bind(user, !editing);
        if (user == null || user.IsDestroyed || director == null)
        {
            foreach (var chip in new[] { row.Operator, row.Frame, row.Hear, row.Group })
            {
                PaintChip(chip, false, false);
                chip.SetInteractable(false);
            }
            ListingStyle.SetInteractable(row.Volume, false);
            return;
        }

        bool local = user.IsLocal;
        bool operates = local || director.Operators.Contains(CameraDirector.KeyOf(user));
        ListingStyle.SetText(row.Operator.Text, CameraWidgetLocale.Operator.Resolve());
        PaintChip(row.Operator, operates, true);
        row.Operator.SetInteractable(!local && !editing);

        bool mayFrame = local || CameraRules.FramingOthersAllowed(user.World);
        bool subject = director.IsSubject(user);
        ListingStyle.SetText(row.Frame.Text, (subject ? CameraWidgetLocale.Framed : CameraWidgetLocale.Frame).Resolve());
        PaintChip(row.Frame, subject, mayFrame);
        row.Frame.SetInteractable(mayFrame && !editing);

        var group = director.GroupOf(user);
        ListingStyle.SetText(row.Group.Text, (group == true ? CameraWidgetLocale.GroupInclude
            : group == false ? CameraWidgetLocale.GroupExclude : CameraWidgetLocale.GroupAuto).Resolve());
        PaintChip(row.Group, group.HasValue, true);
        row.Group.SetInteractable(!editing);

        Show(row.HearHost, !local);
        Show(row.VolumeHost, !local);
        Show(row.Percent.Slot, !local);
        if (local)
            return;
        var hearing = user.LocalVoiceModeOverride;
        ListingStyle.SetText(row.Hear.Text, CameraWidgetLocale.Hear(HearingName(hearing)).Resolve());
        PaintChip(row.Hear, hearing.HasValue, true);
        row.Hear.SetInteractable(!editing);
        float volume = user.LocalVolume;
        if (!row.Volume.PushedNow)
        {
            ListingStyle.SetSlider(row.Volume, 0f, User.MaxLocalVolume, volume);
            ListingStyle.SetText(row.Percent, Percent(volume));
        }
        ListingStyle.SetInteractable(row.Volume, !editing);
    }

    private static Localization.LocaleText HearingName(VoiceMode? mode) => mode switch
    {
        VoiceMode.Mute => CameraWidgetLocale.HearMute,
        VoiceMode.Shout => CameraWidgetLocale.HearShout,
        VoiceMode.Broadcast => CameraWidgetLocale.HearBroadcast,
        _ => CameraWidgetLocale.HearDefault,
    };

    private static VoiceMode? NextHearing(VoiceMode? mode) => mode switch
    {
        null => VoiceMode.Mute,
        VoiceMode.Mute => VoiceMode.Shout,
        VoiceMode.Shout => VoiceMode.Broadcast,
        _ => null,
    };

    private static bool? NextGroup(bool? group) => group switch
    {
        null => true,
        true => false,
        _ => null,
    };

    private static string Percent(float volume) => $"{volume * 100f:0}%";

    // local hearing settings belong to the target's world, so set on that world's update
    private void Hear(User user)
    {
        var world = user.World;
        if (user.IsLocal || world == null || world.IsDestroyed)
            return;
        var next = NextHearing(user.LocalVoiceModeOverride);
        world.RunSynchronously(() =>
        {
            if (user.IsDestroyed)
                return;
            user.LocalVoiceModeOverride = next;
            MarkChanged();
        });
    }

    private static void SetVolume(User user, float volume)
    {
        var world = user.World;
        if (world == null || world.IsDestroyed)
            return;
        world.RunSynchronously(() =>
        {
            if (!user.IsDestroyed)
                user.LocalVolume = volume;
        });
    }

    // STREAM

    private void BuildStream(Slot page)
    {
        _offline = SettingsUI.Fill(page, "Offline", 0f, SoundHeight, 0f, 0f);
        var address = Row(_offline, "Address", Top(0), LineHeight, 0f, 0f);
        RowLabel(address, CameraWidgetLocale.Address, LabelShare);
        _address = Field(FieldHost(address), CameraDirector.DefaultObsAddress, d => d.ObsAddress, (d, v) => d.ObsAddress = v);
        var password = Row(_offline, "Password", Top(1), LineHeight, 0f, 0f);
        RowLabel(password, CameraWidgetLocale.Password, LabelShare);
        _password = Field(FieldHost(password), CameraWidgetLocale.NoPassword, d => d.ObsPassword, (d, v) => d.ObsPassword = v, mask: true);
        var buttons = Row(_offline, "Buttons", Top(2), LineHeight, 0f, 0f);
        _connect = Chip(Cell(buttons, "Connect", 0, 2), CameraWidgetLocale.Connect, ConnectObs, live: d => !d.ObsConnecting);
        FreeChip(Cell(buttons, "StartObs", 1, 2), CameraWidgetLocale.StartObs, StartObs, () => _obsPath != null && !_obsRunning);
        var help = Label(Row(_offline, "Help", Top(3), 36f, 0f, 0f), "Text",
            string.Empty, DashTheme.FontSmall, DashTheme.TextDim,
            TextHorizontalAlignment.Left, float2.Zero, float2.One, float2.Zero, float2.Zero);
        LocaleTextRegistry.Bind(help, CameraWidgetLocale.ObsHelp);
        help.WordWrap.Value = true;
        _obsError = Label(Row(_offline, "Error", Top(3) + 40f, 36f, 0f, 0f), "Text", string.Empty, DashTheme.FontSmall,
            DashTheme.Negative, TextHorizontalAlignment.Left, float2.Zero, float2.One, float2.Zero, float2.Zero);
        _obsError.WordWrap.Value = true;

        _online = SettingsUI.Fill(page, "Online", 0f, SoundHeight, 0f, 0f);
        _obsState = Label(Row(_online, "State", Top(0), LineHeight, 0f, 0f), "Text", CameraWidgetLocale.Idle.Resolve(), DashTheme.FontBody, DashTheme.Text,
            TextHorizontalAlignment.Left, float2.Zero, float2.One, float2.Zero, float2.Zero, SemiboldFont);
        var stream = Row(_online, "Stream", Top(1), LineHeight, 0f, 0f);
        RowLabel(stream, CameraWidgetLocale.Stream, LabelShare);
        _streamButton = Chip(FieldHost(stream), CameraWidgetLocale.StartLabel, d => Output(d.Obs, stream: true),
            live: d => d.Obs.IsConnected && !Moving(d.Obs.StreamState), painted: true);
        var record = Row(_online, "Record", Top(2), LineHeight, 0f, 0f);
        RowLabel(record, CameraWidgetLocale.Record, LabelShare);
        _recordButton = Chip(FieldHost(record), CameraWidgetLocale.StartLabel, d => Output(d.Obs, stream: false),
            live: d => d.Obs.IsConnected && !Moving(d.Obs.RecordState), painted: true);
        // these also stop a live stream or recording with no confirm, so act on release
        _streamButton.Button.ActOnRelease.Value = true;
        _recordButton.Button.ActOnRelease.Value = true;
        SwitchRow(_online, "AutoMirror", CameraWidgetLocale.AutoMirror, Top(3), d => d.AutoMirror, (d, v) => d.AutoMirror = v);
        var disconnect = Row(_online, "Disconnect", Top(4), LineHeight, 0f, 0f);
        Chip(Cell(disconnect, "Disconnect", 0, 2), CameraWidgetLocale.Disconnect, d => _ = d.Obs.DisconnectAsync(), live: d => d.Obs.IsConnected);

        // stream sound output, same choice as the audio settings
        var sound = SettingsUI.Child(page, "Sound", float2.Zero, new float2(1f, 0f), float2.Zero, new float2(0f, SoundHeight));
        Caption(sound, "Caption", CameraWidgetLocale.StreamSound, 0f);
        var device = Row(sound, "Device", 22f, LineHeight, 0f, 0f);
        _soundChip = FreeChip(device, CameraWidgetLocale.None, PickSoundDevice, () => Lumora.Audio.StreamOutputs.Supported);

        SetActive(_online, false);
    }

    private static Slot FieldHost(Slot row)
        => SettingsUI.Child(row, "Field", new float2(LabelShare, 0f), float2.One, new float2(0f, 2f), new float2(0f, -2f));

    private void RefreshStream()
    {
        var director = Director;
        var obs = director?.Obs;
        bool linked = obs?.IsConnected ?? false;
        Show(_offline, !linked);
        Show(_online, linked);

        if (!_outputsRead)
        {
            _outputsRead = true;
            _outputs = ReadOutputs();
        }
        if (_soundChip != null)
            ListingStyle.SetText(_soundChip.Text, SoundName(EngineSettings.StreamOutputDevice));

        if (director == null || obs == null)
            return;
        if (!linked)
        {
            if (_connect != null)
                ListingStyle.SetText(_connect.Text, (director.ObsConnecting ? CameraWidgetLocale.Connecting : CameraWidgetLocale.Connect).Resolve());
            if (_obsError != null)
                ListingStyle.SetText(_obsError, _obsNote.Length > 0 ? _obsNote : obs.LastError ?? string.Empty);
            return;
        }

        if (_obsState != null)
        {
            var state = CameraWidgetLocale.Idle;
            if (obs.Streaming && obs.Recording)
                state = CameraWidgetLocale.LiveAndRecording(Clock(obs.StreamDuration), Clock(obs.RecordDuration));
            else if (obs.Streaming)
                state = CameraWidgetLocale.Live(Clock(obs.StreamDuration));
            else if (obs.Recording)
                state = CameraWidgetLocale.Recording(Clock(obs.RecordDuration));
            ListingStyle.SetText(_obsState, state.Resolve());
        }
        PaintOutput(_streamButton, obs.Streaming, obs.StreamState);
        PaintOutput(_recordButton, obs.Recording, obs.RecordState);
    }

    // stopped red (press starts), starting yellow, started green (press stops), stopping orange. each mixed halfway
    // to white so the label stays readable
    private static void PaintOutput(SettingsChip? chip, bool active, string? state)
    {
        if (chip == null)
            return;
        Localization.LocaleText label;
        color fill;
        if (state != null && state.EndsWith("_STARTING", StringComparison.Ordinal))
        {
            label = CameraWidgetLocale.Starting;
            fill = DashTheme.Warning;
        }
        else if (state != null && state.EndsWith("_STOPPING", StringComparison.Ordinal))
        {
            label = CameraWidgetLocale.Stopping;
            fill = Mix(DashTheme.Negative, DashTheme.Warning, 0.5f);
        }
        else if (active)
        {
            label = CameraWidgetLocale.Stop;
            fill = DashTheme.Positive;
        }
        else
        {
            label = CameraWidgetLocale.StartLabel;
            fill = DashTheme.Negative;
        }
        ListingStyle.SetText(chip.Text, label.Resolve());
        PaintChip(chip, true, true, Mix(fill, color.White, 0.5f));
    }

    private static bool Moving(string? state)
        => state != null && (state.EndsWith("_STARTING", StringComparison.Ordinal) || state.EndsWith("_STOPPING", StringComparison.Ordinal));

    private static color Mix(in color a, in color b, float t)
        => new(a.r + (b.r - a.r) * t, a.g + (b.g - a.g) * t, a.b + (b.b - a.b) * t, 1f);

    private static string Clock(TimeSpan? duration)
    {
        var time = duration ?? TimeSpan.Zero;
        return $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}";
    }

    private static void Output(ObsLink obs, bool stream)
    {
        if (stream)
            _ = obs.Streaming ? obs.StopStreamAsync() : obs.StartStreamAsync();
        else
            _ = obs.Recording ? obs.StopRecordAsync() : obs.StartRecordAsync();
    }

    // use the field text even if uncommitted, a typed value is still the one meant
    private void ConnectObs(CameraDirector director)
    {
        string address = _address?.Text.Value ?? director.ObsAddress;
        string password = _password?.Text.Value ?? director.ObsPassword;
        if (!CameraDirector.TryAddress(address, out _, out _))
        {
            _obsNote = CameraWidgetLocale.ObsUnreachable.Resolve();
            return;
        }
        _obsNote = string.Empty;
        _ = director.ConnectObsAsync(address, password);
    }

    // off the update, listing every process is slow enough to hitch
    private void CheckObs()
    {
        _obsChecking = true;
        _ = Task.Run(() =>
        {
            try
            {
                string? path = FindObs();
                bool running = false;
                if (path != null)
                {
                    var found = Process.GetProcessesByName("obs64");
                    running = found.Length > 0;
                    foreach (var process in found)
                        process.Dispose();
                }
                _obsPath = path;
                _obsRunning = running;
            }
            catch (Exception)
            {
                _obsPath = null;
            }
            finally
            {
                _obsChecking = false;
                MarkChanged();
            }
        });
    }

    private static string? FindObs()
    {
        if (!OperatingSystem.IsWindows())
            return null;
        foreach (var folder in new[] { Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86 })
        {
            string root = Environment.GetFolderPath(folder);
            if (root.Length == 0)
                continue;
            string path = Path.Combine(root, "obs-studio", "bin", "64bit", "obs64.exe");
            if (File.Exists(path))
                return path;
        }
        return null;
    }

    // OBS looks for its data next to the exe so it has to start in its own folder, cheers OBS
    private void StartObs()
    {
        string? path = _obsPath;
        if (path == null || _obsRunning)
            return;
        try
        {
            Process.Start(new ProcessStartInfo(path)
            {
                WorkingDirectory = Path.GetDirectoryName(path) ?? string.Empty,
                UseShellExecute = true,
            })?.Dispose();
            _obsRunning = true;
            _obsNote = string.Empty;
        }
        catch (Exception ex)
        {
            _obsNote = CameraWidgetLocale.ObsDidNotStart(ex.Message).Resolve();
        }
    }

    private string SoundName(string id)
    {
        if (id.Length == 0)
            return CameraWidgetLocale.None.Resolve();
        foreach (var output in _outputs)
        {
            if (string.Equals(output.Id, id, StringComparison.Ordinal))
                return output.Name;
        }
        return CameraWidgetLocale.DeviceGone.Resolve();
    }

    // linux lists them with sound server round trips, so a press here takes the last list and asks again for the next
    private static IReadOnlyList<AudioOutputEndpoint> ReadOutputs()
    {
        if (OperatingSystem.IsWindows())
            return Lumora.Audio.StreamOutputs.Enumerate();
        Lumora.Audio.StreamOutputs.RefreshInBackground();
        return Lumora.Audio.StreamOutputs.Known;
    }

    private void PickSoundDevice()
    {
        _outputs = ReadOutputs();
        var outputs = _outputs;
        string current = EngineSettings.StreamOutputDevice;
        int selected = 0;
        for (int i = 0; i < outputs.Count; i++)
        {
            if (string.Equals(outputs[i].Id, current, StringComparison.Ordinal))
                selected = i + 1;
        }
        var request = new ModalRequest
        {
            Title = CameraWidgetLocale.StreamSound,
            Message = CameraWidgetLocale.SoundMessage,
            Invoker = Slot,
            CancelIndex = 0,
            SelectedChoice = selected,
        };
        request.AddChoice(CameraWidgetLocale.None);
        for (int i = 0; i < outputs.Count; i++)
            request.AddChoice(outputs[i].Name);
        request.AddOption(CameraWidgetLocale.Cancel);
        request.AddOption(CameraWidgetLocale.Use, ModalOptionStyle.Accent);
        request.Completed = result =>
        {
            if (result.Index != 1 || result.Choice < 0 || result.Choice > outputs.Count)
                return;
            EngineSettings.StreamOutputDevice = result.Choice == 0 ? string.Empty : outputs[result.Choice - 1].Id;
            MarkChanged();
        };
        ModalHost.For(CameraPanel.ModalContext(Slot))?.Open(request);
    }

    // CHAT

    private void BuildChat(Slot page)
    {
        var channel = Row(page, "Channel", Top(0), LineHeight, 0f, 0f);
        RowLabel(channel, CameraWidgetLocale.Channel, LabelShare);
        Field(FieldHost(channel), CameraWidgetLocale.ChannelName, d => d.ChatChannel, (d, v) => d.ChatChannel = v);
        _chatStatus = Label(Row(page, "Status", Top(1), 20f, 0f, 0f), "Text", string.Empty, DashTheme.FontSmall, DashTheme.TextDim,
            TextHorizontalAlignment.Left, float2.Zero, float2.One, float2.Zero, float2.Zero);

        // long lines get clipped at the card edge, not wrapped, one line per message
        var lines = SettingsUI.Fill(page, "Lines", 0f, LineHeight + 28f, 0f, Top(1) + 24f);
        lines.AttachComponent<Mask>();
        for (int i = 0; i < ChatLines; i++)
        {
            var text = Label(Row(lines, "Line" + i, i * ChatLinePitch, ChatLineHeight, 0f, 0f), "Text", string.Empty,
                DashTheme.FontSmall, DashTheme.Text, TextHorizontalAlignment.Left, float2.Zero, float2.One, float2.Zero, float2.Zero);
            text.RichText.Value = true;
            text.TrueTagColors.Value = true;
            _chatLines[i] = text;
        }

        _chatNote = Label(SettingsUI.Child(page, "Note", float2.Zero, new float2(1f, 0f), new float2(0f, LineHeight + 4f),
                new float2(0f, LineHeight + 24f)), "Text", string.Empty, DashTheme.FontSmall, DashTheme.TextDim,
            TextHorizontalAlignment.Left, float2.Zero, float2.One, float2.Zero, float2.Zero);

        var buttons = SettingsUI.Child(page, "Buttons", float2.Zero, new float2(1f, 0f), float2.Zero, new float2(0f, LineHeight));
        FreeChip(Cell(buttons, "PopOut", 0, 2), CameraWidgetLocale.PopOut, PopOut, () => (Director?.ChatChannel.Length ?? 0) > 0);
        FreeChip(Cell(buttons, "PutInWorld", 1, 2), CameraWidgetLocale.PutInWorld, PutInWorld,
            () => FocusedWorld != null && (Director?.ChatChannel.Length ?? 0) > 0);
    }

    private void RefreshChat()
    {
        var director = Director;
        string channel = director?.ChatChannel ?? string.Empty;
        var chat = channel.Length > 0 ? director!.Chat : null;
        if (_chatStatus != null)
            ListingStyle.SetText(_chatStatus, chat == null ? CameraWidgetLocale.NoChannel.Resolve() : "twitch.tv/" + channel + " · " + chat.Status);
        if (_chatNote != null)
            ListingStyle.SetText(_chatNote, _chatNoteText);

        var history = chat?.History;
        int count = history?.Count ?? 0;
        string last = count > 0 ? history![count - 1].Id : string.Empty;
        if (ReferenceEquals(chat, _shownChat) && count == _shownCount && string.Equals(last, _shownLast, StringComparison.Ordinal))
            return;
        _shownChat = chat;
        _shownCount = count;
        _shownLast = last;

        int first = System.Math.Max(0, count - ChatLines);
        for (int i = 0; i < ChatLines; i++)
        {
            var text = _chatLines[i];
            if (text == null)
                continue;
            int index = first + i;
            ListingStyle.SetText(text, index < count ? Line(history![index]) : string.Empty);
        }
    }

    // typed tags get defused, this renders as plain text so a viewer can't restyle the card
    private string Line(TwitchChatMessage message)
    {
        _line.Clear();
        string name = message.DisplayName.Length > 0 ? message.DisplayName : message.Login;
        _line.Append("<color=").Append(SafeColor(message.Color)).Append('>').Append(Defuse(name)).Append("</color>");
        _line.Append(message.IsAction ? " " : ": ").Append(Defuse(message.Text));
        return _line.ToString();
    }

    private static string SafeColor(string? hex)
    {
        const string fallback = "#A9A6C2";
        if (string.IsNullOrEmpty(hex) || hex.Length != 7 || hex[0] != '#')
            return fallback;
        for (int i = 1; i < 7; i++)
        {
            if (!Uri.IsHexDigit(hex[i]))
                return fallback;
        }
        return hex;
    }

    private static string Defuse(string? text) => string.IsNullOrEmpty(text) ? string.Empty : text.Replace('<', '‹');

    private void PopOut()
    {
        var chat = Director?.Chat;
        if (chat == null)
        {
            _chatNoteText = CameraWidgetLocale.SetChannel.Resolve();
            return;
        }
        _chatNoteText = string.Empty;
        if (_popped == null || _popped.IsDestroyed)
        {
            var root = Templates.Userspace.LocalRoot;
            if (root == null || root.IsDestroyed)
                root = World.RootSlot;
            _popped = root.AddSlot("Camera Chat");
            var panel = _popped.AttachComponent<TwitchChatPanel>();
            panel.Chat.Target = chat;
            var grab = _popped.AttachComponent<Grabbable>();
            grab.Scalable.Value = true;
        }
        PlaceInFront(_popped, FocusedWorld);
    }

    private void PutInWorld()
    {
        var world = FocusedWorld;
        string channel = Director?.ChatChannel ?? string.Empty;
        if (world?.RootSlot == null || channel.Length == 0)
            return;
        if (!world.AllowsItemSpawning
            || world.DataModelPermissions?.AllowsDomain(world.LocalUser, DataModelPermissionDomain.Spawn) == false)
        {
            _chatNoteText = CameraWidgetLocale.NoChat.Resolve();
            return;
        }
        _chatNoteText = string.Empty;
        world.RunSynchronously(() =>
        {
            var root = world.RootSlot;
            if (world.IsDestroyed || root == null || root.IsDestroyed)
                return;
            try
            {
                using var own = world.EnterSpawnAllocation();
                var slot = root.AddSlot("Twitch Chat");
                var chat = slot.AttachComponent<TwitchChat>();
                chat.Channel.Value = channel;
                var panel = slot.AttachComponent<TwitchChatPanel>();
                panel.Chat.Target = chat;
                slot.AttachComponent<Grabbable>().Scalable.Value = true;
                PlaceInFront(slot, world);
            }
            catch (UnauthorizedAccessException)
            {
                _chatNoteText = CameraWidgetLocale.NoChat.Resolve();
                MarkChanged();
            }
        });
    }

    // arm's length along the flattened head forward, a bit under the eyes, facing back at the user. the panel is in
    // pixels, the scale gives it a size in the room
    private static void PlaceInFront(Slot slot, World? world)
    {
        var user = world?.LocalUser?.Root;
        float scale = PanelHeightMeters / TwitchChatPanel.PanelHeight;
        if (user?.HeadSlot == null)
        {
            slot.GlobalPosition = new float3(0f, 1.4f, -PanelDistance);
            slot.GlobalRotation = floatQ.Identity;
            slot.GlobalScale = float3.One * scale;
            return;
        }
        var head = user.HeadPosition;
        var forward = user.HeadRotation * float3.Backward;
        forward.y = 0f;
        forward = forward.LengthSquared > 1e-6f ? forward.Normalized : float3.Backward;
        slot.GlobalPosition = head + forward * PanelDistance + float3.Down * 0.1f;
        var toViewer = head - slot.GlobalPosition;
        toViewer.y = 0f;
        slot.GlobalRotation = toViewer.LengthSquared > 1e-6f
            ? floatQ.AxisAngleRad(float3.Up, MathF.Atan2(toViewer.x, toViewer.z))
            : floatQ.Identity;
        slot.GlobalScale = float3.One * scale;
    }

    // LIST ROWS

    private sealed class AnchorTemplate : ListingRowTemplate
    {
        private readonly CameraPagesWidgetPreset _owner;

        public AnchorTemplate(CameraPagesWidgetPreset owner) => _owner = owner;

        public override float Height => AnchorRowHeight;
        public override bool UsesRowBackground => false;
        public override void ConfigureRow(Slot row, ListingStyle style) { }
        public override ListingRow Build(ListingView view, UIBuilder builder, Slot row) => _owner.BuildAnchorRow(row);
    }

    private sealed class AnchorRow : ListingRow
    {
        public CameraPagesWidgetPreset Owner = null!;
        public SettingsChip Chip = null!;

        public override void Bind(ListingItem item) => Owner.BindAnchor(this, item);
    }

    private sealed class UserTemplate : ListingRowTemplate
    {
        private readonly CameraPagesWidgetPreset _owner;

        public UserTemplate(CameraPagesWidgetPreset owner) => _owner = owner;

        public override float Height => UserRowHeight;
        public override bool UsesRowBackground => false;
        public override void ConfigureRow(Slot row, ListingStyle style) { }
        public override ListingRow Build(ListingView view, UIBuilder builder, Slot row) => _owner.BuildUserRow(row);
    }

    private sealed class UserRow : ListingRow
    {
        public CameraPagesWidgetPreset Owner = null!;
        public Text Name = null!;
        public ProfileLink NameLink = null!;
        public SettingsChip Operator = null!;
        public SettingsChip Frame = null!;
        public SettingsChip Hear = null!;
        public SettingsChip Group = null!;
        public Slot HearHost = null!;
        public Slot VolumeHost = null!;
        public Slider Volume = null!;
        public Text Percent = null!;

        public override void Bind(ListingItem item) => Owner.BindUser(this, item);
    }
}
