// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Layout;
using Helio.UI.Listing;
using Lumora.Core.Input;
using Lumora.Core.Input.Actions;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Core.Media;
using Lumora.Core.Networking.Web;
using FontFallback = Lumora.Core.Assets.FontFallback;

namespace Lumora.Core.Components.UI;

// virtualise rows to avoid exceeding the canvas chunk budget and rebuilding offscreen controls on hover - xlinka
[ComponentCategory("Hidden")]
[UserspaceOnly]
public sealed partial class SettingsScreen : DashboardScreen
{
    private const string KindBinding = "binding";
    private const string KindLocomotion = "locomotion";
    private const string KindNavCategory = "nav";
    private const string KindWebAccess = "webaccess";
    private const string KindEyePreview = "eyepreview";
    private const string KindVideoMemory = "videomemory";
    private const string KindHeight = "height";
    private const string KindFontPath = "fontpath";
    private const string AudioPath = "audio";
    private const string GeneralPath = "general";

    // web access rows sort after the rest of General (all Order 0), so the section stays last however often it's rebuilt
    private const long WebAccessOrder = 1L << 20;
    // favourites rebuild the same way and sit just above Web Access
    private const long FavouritesOrder = 1L << 19;

    private const float RefreshInterval = 0.1f;

    private Dashboard? _dashboard;
    private readonly SettingsFonts _fonts = new();
    private ListingStyle _style = new ListingStyle();
    private ListingStyle _sidebarStyle = new ListingStyle();
    private readonly ListingItemSource _categories = new();
    private readonly ListingItemSource _entries = new();
    private ListingView? _sidebarView;
    private ListingView? _entryView;
    private RectTransform? _entryViewport;
    private DashScrollbar? _entryScrollbar;
    private readonly SettingsRowFit _rowFit = new();
    private Text? _title;
    private ListingItem? _activeItem;
    private string _activeCategory = string.Empty;
    private float _refreshAccum;
    private ListingDropdown? _inputDeviceChoice;
    private ListingDropdown? _outputDeviceChoice;
    private ListingDropdown? _streamDeviceChoice;
    private readonly List<ListingItem> _webAccessRows = new();
    private int _webAccessVersion = -1;
    private readonly List<ListingItem> _favouriteRows = new();
    private int _favouritesVersion = -1;
    private ListingSlider? _heightRow;
    private ListingSlider? _tooltipDelayRow;
    private ListingChoice? _hotbarPositionChoice;
    private ListingChoice? _hotbarAlignmentChoice;
    private bool? _hotbarVertical;
    private LocaleText _controlsStatus = "Settings.Controls.Hint".AsLocale("Click a binding to add, replace or remove buttons. Escape cancels input capture.");
    private bool _localeHooked;

    // BUILD

    protected override void BuildContent(UIBuilder builder)
    {
        _dashboard = Dashboard.Of(Slot);
        _fonts.Regular = _dashboard?.Font.Target;
        _fonts.Semibold = _dashboard?.FontSemibold.Target;
        _fonts.Bold = _dashboard?.FontBold.Target;
        _fonts.Monospace = _dashboard?.FontMono.Target;

        _style = new ListingStyle
        {
            Font = _fonts.Body,
            Accent = DashTheme.Accent,
            RowHeight = SettingsMetrics.RowHeight,
            RowSpacing = DashTheme.Gap,
        };
        _sidebarStyle = new ListingStyle
        {
            Font = _fonts.Medium,
            Accent = DashTheme.Accent,
            RowHeight = SettingsMetrics.NavHeight,
            RowSpacing = SettingsMetrics.NavSpacing,
        };

        if (Folded)
        {
            BuildFolded(builder.Current);
            return;
        }

        var root = builder.Current;
        var split = root.AttachComponent<HorizontalLayout>();
        split.Spacing.Value = DashTheme.GapLarge;
        split.PaddingLeft.Value = DashTheme.GapLarge;
        split.PaddingRight.Value = DashTheme.GapLarge;
        split.PaddingTop.Value = DashTheme.GapLarge;
        split.PaddingBottom.Value = DashTheme.GapLarge;
        split.StretchWidth.Value = false;
        split.StretchHeight.Value = true;

        BuildCategories();
        BuildEntries();

        // bare rail, no card or outline, only the current item gets a wash. first item lines up with the title
        var railHost = AddColumn(root, "Sidebar", SettingsMetrics.SidebarWidth);
        // rail shrinks before the rows do, down to its longest word
        railHost.GetComponent<LayoutElement>()!.MinWidth.Value = SettingsMetrics.SidebarMinWidth;
        float railTop = (SettingsMetrics.TitleHeight - SettingsMetrics.NavHeight) * 0.5f;
        var railViewport = SettingsUI.Fill(railHost, "Viewport", 0f, DashTheme.Gap, 0f, railTop);
        var railTemplates = new ListingTemplateMapper { DefaultHeight = SettingsMetrics.NavHeight };
        railTemplates.MapKind(KindNavCategory, new SettingsNavTemplate(_fonts, PickCategory));
        _sidebarView = ListingView.Attach(railViewport, _sidebarStyle, railTemplates, _categories);
        if (_sidebarView.Scroll != null)
            _sidebarView.Scroll.RowsActOnRelease.Value = false;

        // no panel fill, the dash already gives every screen a panel and a second same-tone one is a box around nothing
        var entryHost = AddColumn(root, "Entries", 0f);
        entryHost.GetComponent<LayoutElement>()!.MinWidth.Value = SettingsMetrics.EntriesMinWidth;
        _title = SettingsUI.Label(entryHost, "Title", _fonts.Strong, DashTheme.FontTitle, DashTheme.Text,
            TextHorizontalAlignment.Left, new float2(0f, 1f), new float2(1f, 1f),
            new float2(DashTheme.Inset, -SettingsMetrics.TitleHeight), new float2(-DashTheme.Inset, 0f));
        var entryViewport = SettingsUI.Fill(entryHost, "Viewport",
            SettingsMetrics.PanelInset, SettingsMetrics.PanelInset,
            SettingsMetrics.PanelInset + DashScrollbar.Width + DashTheme.Gap, SettingsMetrics.TitleHeight);
        _entryViewport = SettingsUI.Rect(entryViewport);
        _entryView = ListingView.Attach(entryViewport, _style, BuildEntryTemplates(), _entries);
        // toggles flipped the moment a drag-scroll began on them, they act on release now and never once the scroll
        // took the drag - xlinka
        if (_entryView.Scroll != null)
            _entryView.Scroll.RowsActOnRelease.Value = true;

        _entryScrollbar = DashScrollbar.OnRightEdge(entryHost,
            SettingsMetrics.PanelInset, SettingsMetrics.TitleHeight, SettingsMetrics.PanelInset);
        _entryScrollbar.Bind(_entryView.Scroll, _entryViewport,
            _entryView.ContentSlot == null ? null : SettingsUI.Rect(_entryView.ContentSlot), MarkDirty);

        var first = _categories.ItemsAt(string.Empty);
        PickCategory(first.Count > 0 ? first[0] : null);

        LocaleManager.Changed += OnLocaleChanged;
        _localeHooked = true;
    }

    public override void OnDestroy()
    {
        if (_localeHooked)
        {
            LocaleManager.Changed -= OnLocaleChanged;
            _localeHooked = false;
        }
        _fold?.Detach();
        base.OnDestroy();
    }

    private void OnLocaleChanged()
    {
        if (IsDestroyed)
            return;
        BuildDeviceChoices(input: true);
        BuildDeviceChoices(input: false);
        BuildStreamDeviceChoices();
        BuildNetworkChoices();
        RefreshHotbarChoices(force: true);
        CloudLocaleChanged();
        _sidebarView?.RefreshValues();
        _entryView?.RefreshValues();
        if (_title != null && _activeItem != null)
            ListingStyle.SetText(_title, _activeItem.Label);
        MarkDirty();
    }

    private ListingTemplateMapper BuildEntryTemplates()
    {
        var labels = new SettingsLabelTemplate(_fonts) { Fit = _rowFit };
        var mapper = new ListingTemplateMapper { DefaultHeight = SettingsMetrics.RowHeight };
        mapper.Map<ListingHeader>(new SettingsSectionTemplate(_fonts));
        mapper.Map<ListingToggle>(new SettingsToggleTemplate(_fonts) { Fit = _rowFit });
        mapper.Map<ListingSlider>(new SettingsSliderTemplate(_fonts) { Fit = _rowFit });
        mapper.Map<ListingChoice>(new SettingsChoiceTemplate(_fonts) { Fit = _rowFit });
        mapper.Map<ListingDropdown>(new SettingsDropdownTemplate(_fonts) { Fit = _rowFit });
        mapper.Map<ListingAction>(new SettingsActionTemplate(_fonts) { Fit = _rowFit });
        mapper.Map<ListingTextField>(new SettingsTextFieldTemplate(_fonts) { Fit = _rowFit });
        mapper.MapKind(KindFontPath, new SettingsTextFieldTemplate(_fonts) { Fit = _rowFit, Browse = BrowseFont });
        mapper.Map<ListingLabel>(labels);
        mapper.MapKind(KindCloudVariablePath, new SettingsLabelTemplate(_fonts) { Fit = _rowFit, CopyValue = true });
        mapper.Fallback(labels);
        mapper.MapKind(KindHeight, new SettingsSliderTemplate(_fonts)
        {
            Fit = _rowFit,
            Side = new SliderSideButton("Settings.General.Height.Measure".AsLocale("Measure"),
                () => HeightMeasure.CanOffer(Engine.Current?.InputInterface), MeasureHeight),
        });
        mapper.MapKind(KindBinding, new SettingsBindingTemplate(_fonts, this) { Fit = _rowFit });
        mapper.MapKind(KindLocomotion, new SettingsLocomotionTemplate(_fonts, this) { Fit = _rowFit });
        mapper.MapKind(KindWebAccess, new WebAccessRowTemplate(_fonts, this) { Fit = _rowFit });
        mapper.MapKind(KindEyePreview, new EyePreviewRowTemplate(_fonts) { Fit = _rowFit });
        mapper.MapKind(KindVideoMemory, new VideoMemoryRowTemplate(_fonts) { Fit = _rowFit });
        mapper.MapKind(KindProse, new SettingsProseTemplate(_fonts) { Fit = _rowFit });
        return mapper;
    }

    private static Slot AddColumn(Slot root, string name, float fixedWidth)
    {
        var column = root.AddSlot(name);
        column.AttachComponent<RectTransform>();
        var element = column.AttachComponent<LayoutElement>();
        if (fixedWidth > 0f)
        {
            element.MinWidth.Value = fixedWidth;
            element.PreferredWidth.Value = fixedWidth;
            element.FlexibleWidth.Value = 0f;
        }
        else
        {
            element.FlexibleWidth.Value = 1f;
        }
        element.FlexibleHeight.Value = 1f;
        return column;
    }

    private void BuildCategories()
    {
        _categories.ClearAll();
        AddCategory("general", "Settings.Category.General".AsLocale("General"));
        AddCategory("audio", "Settings.Category.Audio".AsLocale("Audio"));
        AddCategory("graphics", "Settings.Category.Graphics".AsLocale("Graphics"));
        AddCategory("movement", "Settings.Category.Movement".AsLocale("Movement"));
        AddCategory("controls", "Settings.Category.Controls".AsLocale("Controls"));
        AddCategory("interface", "Settings.Category.Interface".AsLocale("Interface"));
        AddCategory(CloudPath, "Settings.Category.CloudVariables".AsLocale("Cloud Variables"));
        AddCategory(NetworkPath, "Settings.Category.Network".AsLocale("Network"));
        AddCategory(BackupPath, "Settings.Category.Backup".AsLocale("Backup"));
    }

    private void AddCategory(string key, LocaleText label)
        => _categories.AddRoot(new ListingCustom(key, KindNavCategory, label));

    private void PickCategory(ListingItem? item)
    {
        if (item == null)
            return;
        // leaving Controls mid rebind must cancel the listener, while it waits every action set is gated off, an
        // abandoned capture looks like dead input
        CancelPendingRebind();
        _activeItem = item;
        _activeCategory = item.Key;
        if (_sidebarView != null)
            _sidebarView.SelectedKey = item.Key;
        // swaps the listing items only, rail/panel/title stay put
        _entryView?.SetPath(item.Key);
        if (_title != null)
            ListingStyle.SetText(_title, item.Label);
        if (item.Key == NetworkPath)
            MeasureNodes(force: false);
        if (item.Key == CloudPath)
            LoadCloudVariables(force: false);
        MarkDirty();
    }

    // ENTRIES

    private void BuildEntries()
    {
        _entries.ClearAll();
        BuildGeneral();
        BuildAudio();
        BuildGraphics();
        BuildMovement();
        BuildControls();
        BuildInterface();
        BuildCloudVariables();
        BuildNetwork();
        BuildBackup();
    }

    private void BuildGeneral()
    {
        const string path = "general";
        Header(path, "You", "Settings.General.Section.You".AsLocale("You"));
        // always metres, imperial changes the label and the slider step, never the value
        _heightRow = Slider(path, "height", "Settings.General.Height".AsLocale("Height"), SettingsCatalog.UserHeight,
            () => EngineSettings.UserHeight, v => EngineSettings.UserHeight = v, DescribeHeight);
        _heightRow.Kind = KindHeight;
        ApplyHeightStep();
        Slider(path, "armreach", "Settings.General.ArmReach".AsLocale("Arm Reach"), SettingsCatalog.ArmReach,
            () => EngineSettings.ArmReach, v => EngineSettings.ArmReach = v, v => $"{v:0.00}x");
        Slider(path, "handspacing", "Settings.General.HandSpacing".AsLocale("Hand Spacing"), SettingsCatalog.HandSpacing,
            () => EngineSettings.HandSpacing, v => EngineSettings.HandSpacing = v, v => $"{v:0}°").DetailText =
            "Settings.General.HandSpacing.Hint".AsLocale("Holds your arms out from your body so they clear a wide or round avatar, for everyone who sees you. In VR your hands stay on your controllers and your elbows move out");
        // lifts a seated player to the eye height above. turning it on measures the headset, so it stays off on a screen
        Toggle(path, "seatedmode", "Settings.General.SeatedMode".AsLocale("Seated Mode"),
            () => EngineSettings.SeatedMode, v => Lumora.Core.Input.SeatedMode.SetEnabled(v),
            "Settings.General.SeatedMode.Hint".AsLocale("Sit in VR, stand at full height"));

        BuildFaceTracking(path);

        Header(path, "Video", "Settings.General.Section.Video".AsLocale("Video"));
        Slider(path, "videoheight", "Settings.General.VideoQuality".AsLocale("Video Quality"), SettingsCatalog.VideoMaxHeight,
            () => EngineSettings.VideoMaxHeight, v => EngineSettings.VideoMaxHeight = (int)v, v => $"{(int)v}p");
        // no browser cookies are read until one is picked here. gets age-gated and member-only links but hands the
        // resolver a logged-in session, so it's opt-in
        _entries.Add(path, ListingChoice.FromEnum<CookiesBrowser>("videocookies",
            "Settings.General.VideoCookies".AsLocale("Video Cookies"),
            () => EngineSettings.VideoCookiesBrowser, v => EngineSettings.VideoCookiesBrowser = v));

        Header(path, "Storage", "Settings.General.Section.Storage".AsLocale("Storage"));
        Slider(path, "assetcache", "Settings.General.AssetCache".AsLocale("Asset Cache"), SettingsCatalog.AssetCacheGigabytes,
            () => EngineSettings.AssetCacheGigabytes, v => EngineSettings.AssetCacheGigabytes = (int)v, v => $"{(int)v} GB");

        _entries.Add(path, new ListingHeader(path + ".h.Favourites", "Settings.General.Section.Favourites".AsLocale("Favourites"))
        {
            Order = FavouritesOrder,
        });
        BuildFavouriteRows();

        _entries.Add(path, new ListingHeader(path + ".h.WebAccess", "Settings.General.Section.WebAccess".AsLocale("Web Access"))
        {
            Order = WebAccessOrder,
        });
        BuildWebAccessRows();
    }

    // one row per face driver, only where it can run. phones have none
    private void BuildFaceTracking(string path)
    {
        if (Engine.IsHandheld)
            return;

        Header(path, "FaceTracking", "Settings.General.Section.FaceTracking".AsLocale("Face Tracking"));
        // every headset build, on some headsets the tracker only shows up because foveated rendering uses it, ffs -xlinka
        Toggle(path, "headseteyetracking", "Settings.General.HeadsetEyeTracking".AsLocale("Headset Eye Tracking"),
            () => EngineSettings.HeadsetEyeTracking, v => EngineSettings.HeadsetEyeTracking = v,
            "Settings.General.HeadsetEyeTracking.Hint".AsLocale("Your avatar's eyes follow your headset's eye tracker, the one foveated rendering uses. Off, they move on their own"));
        if (HasDesktopWindow)
        {
            Toggle(path, "babbletracking", "Settings.General.BabbleTracking".AsLocale("Babble"),
                () => EngineSettings.BabbleTracking, v => EngineSettings.BabbleTracking = v,
                "Settings.General.BabbleTracking.Hint".AsLocale("From the Babble app, or its runtime on a Steam Frame"));
            _entries.Add(path, new ListingTextField("babbleport", "Settings.General.BabblePort".AsLocale("Babble Port"))
            {
                DetailText = "Settings.General.BabblePort.Hint".AsLocale("Match the port set in the Babble app"),
                Placeholder = SettingsCatalog.DefaultBabblePort.ToString(),
                MaxLength = 5,
                Read = () => EngineSettings.BabblePort.ToString(),
                Write = text => WritePort(text, SettingsCatalog.DefaultBabblePort, port => EngineSettings.BabblePort = port),
            });
            Toggle(path, "steamlinkface", "Settings.General.SteamLinkFace".AsLocale("Steam Link"),
                () => EngineSettings.SteamLinkFace, v => EngineSettings.SteamLinkFace = v,
                "Settings.General.SteamLinkFace.Hint".AsLocale("From Steam Link in VR. Needs OSC port Custom in SteamVR"));
            _entries.Add(path, new ListingTextField("steamlinkport", "Settings.General.SteamLinkPort".AsLocale("Steam Link Port"))
            {
                DetailText = "Settings.General.SteamLinkPort.Hint".AsLocale("Match the Custom OSC port in SteamVR's Steam Link settings"),
                Placeholder = SettingsCatalog.DefaultSteamLinkPort.ToString(),
                MaxLength = 5,
                Read = () => EngineSettings.SteamLinkPort.ToString(),
                Write = text => WritePort(text, SettingsCatalog.DefaultSteamLinkPort, port => EngineSettings.SteamLinkPort = port),
            });
            Toggle(path, "vrcfacetracking", "Settings.General.VrcFaceTracking".AsLocale("VRCFaceTracking"),
                () => EngineSettings.VrcFaceTracking, v => EngineSettings.VrcFaceTracking = v,
                "Settings.General.VrcFaceTracking.Hint".AsLocale("Enable this before starting VRCFaceTracking. Restart VRCFaceTracking if no tracking appears"));
            _entries.Add(path, new ListingTextField("vrcfacetrackingport", "Settings.General.VrcFaceTrackingPort".AsLocale("VRCFaceTracking Port"))
            {
                DetailText = "Settings.General.VrcFaceTrackingPort.Hint".AsLocale("Match the destination port in VRCFaceTracking"),
                Placeholder = SettingsCatalog.DefaultVrcFaceTrackingPort.ToString(),
                MaxLength = 5,
                Read = () => EngineSettings.VrcFaceTrackingPort.ToString(),
                Write = text => WritePort(text, SettingsCatalog.DefaultVrcFaceTrackingPort, port => EngineSettings.VrcFaceTrackingPort = port),
            });
        }
        if (OperatingSystem.IsWindows() && !Engine.IsWine)
        {
            _entries.Add(path, new ListingChoice("pimaxeyes", "Settings.General.PimaxEyes".AsLocale("Pimax Dream Air Eyes"))
            {
                DetailText = "Settings.General.PimaxEyes.Hint".AsLocale("For Pimax Play, enable Eye Tracking Data OSC Transmission. Leave off for OpenXR or the VRCFaceTracking module."),
                Options = new[] { "Off", "Pimax Play (OSC)", "DreamAirTracking" },
                Read = () => (int)EngineSettings.PimaxEyes,
                Write = index => EngineSettings.PimaxEyes = (EngineSettings.PimaxEyeSource)index,
            });
            _entries.Add(path, new ListingTextField("pimaxeyeport", "Settings.General.PimaxEyePort".AsLocale("Pimax Eye Port"))
            {
                DetailText = "Settings.General.PimaxEyePort.Hint".AsLocale("Leave blank for Pimax Play on 9000 or DreamAirTracking on 9400. Only accepts data from this PC."),
                Placeholder = "Auto",
                MaxLength = 5,
                Read = () => EngineSettings.PimaxEyePort == 0 ? string.Empty : EngineSettings.PimaxEyePort.ToString(),
                Write = text => WritePort(text, 0, port => EngineSettings.PimaxEyePort = port),
            });
            Toggle(path, "sranipaltracking", "Settings.General.SRanipalTracking".AsLocale("VIVE Eye and Lip"),
                () => EngineSettings.SRanipalTracking, v => EngineSettings.SRanipalTracking = v,
                FaceTrackingHolder.SRanipal != null
                    ? "Settings.General.SRanipalTracking.HeldByLayer".AsLocale(
                        "Eye and lip come through HTC's facial tracking OpenXR layer, which runs SRanipal inside every VR game")
                    : "Settings.General.SRanipalTracking.Hint".AsLocale("Through the SRanipal runtime, which may ask for admin rights on start"));
        }
        _entries.Add(path, new ListingCustom("eyepreview", KindEyePreview, "Settings.General.EyePreview".AsLocale("Eye Preview"))
        {
            DetailText = "Settings.General.EyePreview.Hint".AsLocale("What your tracker is sending right now. Still pupils and no numbers mean nothing is coming in"),
        });
        // under the preview so a change shows at once. applied before eye data goes out, so other users see it too
        Slider(path, "eyespeed", "Settings.General.EyeSpeed".AsLocale("Eye Speed"), SettingsCatalog.EyeSpeed,
            () => EngineSettings.EyeSpeed, v => EngineSettings.EyeSpeed = v, DescribeSpeed).DetailText =
            "Settings.General.EyeSpeed.Hint".AsLocale("How quickly your avatar's eyes follow your tracker, for everyone who sees you. Lower calms a jittery tracker");
        Slider(path, "blinkspeed", "Settings.General.BlinkSpeed".AsLocale("Blink Speed"), SettingsCatalog.BlinkSpeed,
            () => EngineSettings.BlinkSpeed, v => EngineSettings.BlinkSpeed = v, DescribeSpeed).DetailText =
            "Settings.General.BlinkSpeed.Hint".AsLocale("How quickly your eyelids follow. Lower smooths fluttering lids, too low and quick blinks stop closing all the way");
    }

    private static readonly LocaleText InstantLabel = "Settings.General.EyeSpeed.Instant".AsLocale("Instant");
    private static readonly LocaleText OffLabel = "Settings.Value.Off".AsLocale("Off");
    private static readonly LocaleText NoCapLabel = "Settings.Value.NoCap".AsLocale("No cap");
    private static string Megabytes(float v) => "Settings.Value.Megabytes".AsLocale("{0} MB", v.ToString("0")).Resolve();

    private static string DescribeSpeed(float value) => value >= 0.995f ? InstantLabel.Resolve() : $"{value * 100f:0}%";

    // blank = app default, out-of-range numbers clamp into range
    private static void WritePort(string text, int fallback, Action<int> set)
    {
        text = (text ?? string.Empty).Trim();
        if (text.Length == 0)
            set(fallback);
        else if (int.TryParse(text, out int port))
            set(port);
    }

    private void BuildFavouriteRows()
    {
        _favouritesVersion = Favourites.Version;
        FavouriteSettingsRows.Build(_entries, GeneralPath, _favouriteRows, FavouritesOrder);
    }

    // WEB ACCESS
    // a prompt can write from any thread so rows rebuild on the WebAccess version counter on the refresh tick -xlinka
    private void BuildWebAccessRows()
    {
        for (int i = 0; i < _webAccessRows.Count; i++)
            _entries.Remove(GeneralPath, _webAccessRows[i].Key);
        _webAccessRows.Clear();

        var access = WebAccess.Shared;
        _webAccessVersion = access.Version;
        var hosts = access.Entries();
        long order = WebAccessOrder;
        for (int i = 0; i < hosts.Count; i++)
        {
            _webAccessRows.Add(_entries.Add(GeneralPath,
                new ListingCustom("webaccess." + hosts[i].Host, KindWebAccess, RowLabel(hosts[i]))
                {
                    Tag = hosts[i].Host,
                    DetailText = RowDetail(hosts[i]),
                    Order = ++order,
                }));
        }

        // nothing decided yet so one dead row, not a header over a hole
        if (_webAccessRows.Count == 0)
        {
            _webAccessRows.Add(_entries.Add(GeneralPath, new ListingLabel("webaccess.none",
                "Settings.General.WebAccessNone".AsLocale("No sites yet"))
            {
                DetailText = "Settings.General.WebAccessNone.Hint".AsLocale("Scripts ask before they reach a new site"),
                Interactable = false,
                Order = ++order,
            }));
        }
    }

    private static LocaleText RowLabel(in WebAccessEntry entry)
        => entry.Scope == AccessScope.Web
            ? entry.Shown
            : "Settings.General.WebAccessScoped".AsLocale("{0}: {1}", entry.Scope.Name.Resolve(), entry.Shown);

    private static LocaleText RowDetail(in WebAccessEntry entry)
    {
        if (!entry.Scope.PerWorld)
        {
            return entry.Reason.Length == 0
                ? LocaleText.Empty
                : "Settings.General.WebAccessReason".AsLocale("The world said: {0}", entry.Reason);
        }
        string world = entry.World.Length > 0 ? entry.World : "Settings.General.WebAccessUnnamedWorld".AsLocale("a world with no name").Resolve();
        if (entry.ForSession)
        {
            return entry.Reason.Length == 0
                ? "Settings.General.WebAccessForSession".AsLocale("Only in {0}, until you leave it", world)
                : "Settings.General.WebAccessForSessionReason".AsLocale("Only in {0}, until you leave it. The world said: {1}", world, entry.Reason);
        }
        return entry.Reason.Length == 0
            ? "Settings.General.WebAccessForWorld".AsLocale("Only in {0}", world)
            : "Settings.General.WebAccessForWorldReason".AsLocale("Only in {0}. The world said: {1}", world, entry.Reason);
    }

    internal void SetWebAccess(string host, bool allowed)
    {
        WebAccess.Shared.Set(host, allowed);
        _entryView?.RefreshValues();
    }

    internal void ForgetWebAccess(string host)
    {
        WebAccess.Shared.Remove(host);
        BuildWebAccessRows();
        _entryView?.RefreshValues();
        MarkDirty();
    }

    private void BuildAudio()
    {
        const string path = AudioPath;
        Header(path, "Volume", "Settings.Audio.Section.Volume".AsLocale("Volume"));
        // master = gain on the mixer's output device. the four below are per-group gains AudioOutput applies by
        // purpose, so a loud video can be turned down alone
        Slider(path, "volume", "Settings.Audio.MasterVolume".AsLocale("Master Volume"), SettingsCatalog.MasterVolume,
            () => EngineSettings.MasterVolume, v => EngineSettings.MasterVolume = v, v => $"{v * 100f:0}%");
        Slider(path, "sfxvolume", "Settings.Audio.SoundEffectVolume".AsLocale("Sound Effects"), SettingsCatalog.SoundEffectVolume,
            () => EngineSettings.SoundEffectVolume, v => EngineSettings.SoundEffectVolume = v, v => $"{v * 100f:0}%");
        Slider(path, "mediavolume", "Settings.Audio.MultimediaVolume".AsLocale("Multimedia"), SettingsCatalog.MultimediaVolume,
            () => EngineSettings.MultimediaVolume, v => EngineSettings.MultimediaVolume = v, v => $"{v * 100f:0}%");
        Slider(path, "voicevolume", "Settings.Audio.VoiceVolume".AsLocale("Voice"), SettingsCatalog.VoiceVolume,
            () => EngineSettings.VoiceVolume, v => EngineSettings.VoiceVolume = v, v => $"{v * 100f:0}%");
        Slider(path, "uivolume", "Settings.Audio.UIVolume".AsLocale("Interface"), SettingsCatalog.UIVolume,
            () => EngineSettings.UIVolume, v => EngineSettings.UIVolume = v, v => $"{v * 100f:0}%");

        Header(path, "Listening", "Settings.Audio.Section.Listening".AsLocale("Listening"));
        Slider(path, "voicedirectionality", "Settings.Audio.VoiceDirectionality".AsLocale("Voice directionality"), SettingsCatalog.VoiceDirectionality,
            () => EngineSettings.VoiceDirectionality, v => EngineSettings.VoiceDirectionality = v, v => $"{v:0.00}x")
            .DetailText = "Settings.Audio.VoiceDirectionality.Hint".AsLocale("How clearly you hear where a voice is, left or right and in front or behind, on headphones and speakers. Changes only what you hear.");
        Slider(path, "voicefalloff", "Settings.Audio.VoiceFalloff".AsLocale("Voice distance falloff"), SettingsCatalog.VoiceFalloff,
            () => EngineSettings.VoiceFalloff, v => EngineSettings.VoiceFalloff = v, v => $"{v:0.00}x")
            .DetailText = "Settings.Audio.VoiceFalloff.Hint".AsLocale("Higher values make distant voices quieter. Nearby voices keep their volume.");
        Slider(path, "voicehearingrange", "Settings.Audio.VoiceHearingRange".AsLocale("Voice hearing range"), SettingsCatalog.VoiceHearingRange,
            () => EngineSettings.VoiceHearingRange, v => EngineSettings.VoiceHearingRange = v, v => $"{v:0} m")
            .DetailText = "Settings.Audio.VoiceHearingRange.Hint".AsLocale("Fade out distant voices beyond this range, relative to your size. Cannot extend whisper range; broadcasts are unchanged.");

        // device choices include the system default, picking hardware is one action
        if (HasDesktopWindow)
        {
            Header(path, "Devices", "Settings.Audio.Section.Devices".AsLocale("Devices"));
            BuildDeviceChoices(input: true);
            BuildDeviceChoices(input: false);
            BuildSpeakerChoice(path);
            // devices are enumerated once at boot, anything plugged in later isn't listed until this runs
            // re-applies the selection too, so a device that came back gets picked up again
            _entries.Add(path, new ListingAction("reloaddevices",
                "Settings.Audio.ReloadDevices".AsLocale("Look again for audio devices"))
            {
                Invoke = ReloadAudioDevices,
                ButtonLabel = "Settings.Audio.ReloadDevicesButton".AsLocale("Reload"),
            });
        }

        Header(path, "Input", "Settings.Audio.Section.Input".AsLocale("Microphone"));
        Toggle(path, "micmute", "Settings.Audio.MicrophoneMuted".AsLocale("Mute Microphone"),
            () => EngineSettings.MicrophoneMuted, v => EngineSettings.MicrophoneMuted = v,
            "Settings.Audio.MicrophoneMuted.Hint".AsLocale("Nothing is captured or sent while this is on"));
        var micMode = ListingChoice.FromEnum<Lumora.Core.Audio.MicMode>("micmode", "Settings.Audio.MicMode".AsLocale("Microphone Mode"),
            () => EngineSettings.MicMode, v => EngineSettings.MicMode = v);
        micMode.Options = new[]
        {
            "Settings.Audio.MicMode.Open".AsLocale("Open").Resolve(),
            "Settings.Audio.MicMode.PushToTalk".AsLocale("Push to Talk").Resolve(),
        };
        micMode.DetailText = "Settings.Audio.MicMode.Hint".AsLocale("Push to Talk sends only while you hold its control, V or mouse button 5 to start with. A headset needs a controller button given to it under Controls");
        _entries.Add(path, micMode);
        // first in the chain, so with normalizing on it only matters for a mic too quiet or too hot for the
        // leveller's range
        Slider(path, "micgain", "Settings.Audio.MicrophoneGain".AsLocale("Microphone Gain"),
            SettingsCatalog.MicrophoneGain,
            () => EngineSettings.MicrophoneGain, v => EngineSettings.MicrophoneGain = v,
            v => $"{v:+0.0;-0.0;0} dB");
        Toggle(path, "voicenormalize", "Settings.Audio.VoiceNormalization".AsLocale("Normalize Voice"),
            () => EngineSettings.VoiceNormalization, v => EngineSettings.VoiceNormalization = v,
            "Settings.Audio.VoiceNormalization.Hint".AsLocale("Evens out a quiet or a loud microphone"));
        Slider(path, "voicetargetlevel", "Settings.Audio.VoiceTargetLevel".AsLocale("Voice Level"),
            SettingsCatalog.VoiceTargetLevel,
            () => EngineSettings.VoiceTargetLevel, v => EngineSettings.VoiceTargetLevel = v,
            v => $"{v:0.0} dB");
        // gate cuts room noise between words, not noise carried over speech
        // noise suppression runs ahead of the gate, removes noise per band and doesnt switch the whole frame off
        Toggle(path, "noisesuppression", "Settings.Audio.NoiseSuppression".AsLocale("Noise Suppression"),
            () => EngineSettings.NoiseSuppression, v => EngineSettings.NoiseSuppression = v,
            "Settings.Audio.NoiseSuppression.Hint".AsLocale("Removes background noise like fans, typing and hum"));
        Slider(path, "gatethreshold", "Settings.Audio.NoiseGateThreshold".AsLocale("Noise Gate"),
            SettingsCatalog.NoiseGateThreshold,
            () => EngineSettings.NoiseGateThreshold, v => EngineSettings.NoiseGateThreshold = v,
            v => v <= 0f ? "Off" : $"{v * 100f:0.0}%");
        Slider(path, "gateattack", "Settings.Audio.NoiseGateAttack".AsLocale("Gate Attack"),
            SettingsCatalog.NoiseGateAttack,
            () => EngineSettings.NoiseGateAttack, v => EngineSettings.NoiseGateAttack = v,
            v => $"{v * 1000f:0} ms");
        Slider(path, "gatehold", "Settings.Audio.NoiseGateHold".AsLocale("Gate Hold"),
            SettingsCatalog.NoiseGateHold,
            () => EngineSettings.NoiseGateHold, v => EngineSettings.NoiseGateHold = v,
            v => $"{v * 1000f:0} ms");
        Slider(path, "gaterelease", "Settings.Audio.NoiseGateRelease".AsLocale("Gate Release"),
            SettingsCatalog.NoiseGateRelease,
            () => EngineSettings.NoiseGateRelease, v => EngineSettings.NoiseGateRelease = v,
            v => $"{v * 1000f:0} ms");
        Header(path, "Voice", "Settings.Audio.Section.Voice".AsLocale("Voice"));
        Slider(path, "whisperattenuation", "Settings.Audio.WhisperAttenuation".AsLocale("Whisper Attenuation"),
            SettingsCatalog.WhisperAttenuationVolume,
            () => EngineSettings.WhisperAttenuationVolume, v => EngineSettings.WhisperAttenuationVolume = v,
            v => $"{v * 100f:0}%");
        // encode bitrate for audio streams you START. costs upstream per listener, hence a setting
        Slider(path, "streambitrate", "Settings.Audio.StreamBitrate".AsLocale("Stream Bitrate"),
            SettingsCatalog.DefaultStreamBitrateKbps,
            () => EngineSettings.DefaultStreamBitrateKbps, v => EngineSettings.DefaultStreamBitrateKbps = (int)v,
            v => $"{v:0} kbps");

        // where the camera sends stream audio. the audio system only opens an output by id on Windows, so only
        // Windows gets this section
        if (HasStreamDevices)
        {
            Header(path, "Stream", "Settings.Audio.Section.Stream".AsLocale("Stream"));
            BuildStreamDeviceChoices();
        }
    }

    // AUDIO DEVICES
    // device IDs stay separate from display labels, empty ID = system default

    private static bool HasLoopbackDevice(IReadOnlyList<string> devices)
    {
        for (int i = 0; i < devices.Count; i++)
        {
            if (Lumora.Core.Audio.AudioInputTypes.IsLoopback(Lumora.Core.Audio.AudioInputTypes.Classify(devices[i])))
                return true;
        }
        return false;
    }

    private static IReadOnlyList<string> AudioDevices(bool input)
    {
        var audio = Engine.Current?.AudioSystem;
        if (audio == null)
            return Array.Empty<string>();
        return input ? audio.InputDeviceNames : audio.OutputDeviceNames;
    }

    private static string SavedDevice(bool input)
        => input ? EngineSettings.AudioInputDevice : EngineSettings.AudioOutputDevice;

    private static void SaveDevice(bool input, string name)
    {
        if (input)
            EngineSettings.AudioInputDevice = name;
        else
            EngineSettings.AudioOutputDevice = name;
    }

    private static int IndexIn(IReadOnlyList<string> devices, string name)
    {
        for (int i = 0; i < devices.Count; i++)
        {
            if (string.Equals(devices[i], name, StringComparison.Ordinal))
                return i;
        }
        return -1;
    }

    // updates existing items in place so reloads keep page order and scroll
    private void BuildDeviceChoices(bool input)
    {
        if (!HasDesktopWindow)
            return;

        var devices = AudioDevices(input);
        var ordered = new List<string>(devices);
        if (input)
        {
            ordered.Sort((a, b) =>
            {
                int byType = Lumora.Core.Audio.AudioInputTypes.CaptureOrder(Lumora.Core.Audio.AudioInputTypes.Classify(a))
                    .CompareTo(Lumora.Core.Audio.AudioInputTypes.CaptureOrder(Lumora.Core.Audio.AudioInputTypes.Classify(b)));
                return byType != 0 ? byType : string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
            });
        }

        var names = new List<string> { "Settings.Audio.SystemDefault".AsLocale("System default").Resolve() };
        var ids = new List<string> { string.Empty };
        var details = new List<string>
        {
            (devices.Count == 0 ? "Settings.Audio.NoDevices".AsLocale("No devices found")
                : "Settings.Audio.UseSystemInput.Hint".AsLocale("Follows whatever the machine is set to")).Resolve(),
        };
        foreach (string name in ordered)
        {
            ids.Add(name);
            names.Add(name);
            details.Add(input ? Lumora.Core.Audio.AudioInputTypes.Describe(Lumora.Core.Audio.AudioInputTypes.Classify(name)) : string.Empty);
        }
        string saved = SavedDevice(input);
        if (saved.Length > 0 && IndexIn(ids, saved) < 0)
        {
            ids.Add(saved);
            names.Add("Settings.Audio.DeviceUnplugged".AsLocale("{0} (not here)", saved).Resolve());
            details.Add(string.Empty);
        }

        var choice = input ? _inputDeviceChoice : _outputDeviceChoice;
        if (choice == null)
        {
            choice = _entries.Add(AudioPath, new ListingDropdown(input ? "inputdevice" : "outputdevice",
                input ? "Settings.Audio.Section.InputDevice".AsLocale("Input Device")
                    : "Settings.Audio.Section.OutputDevice".AsLocale("Output Device"))
            {
                Options = names,
                Read = () => IndexIn(ids, SavedDevice(input)),
                Write = _ => { },
            });
            if (input) _inputDeviceChoice = choice;
            else _outputDeviceChoice = choice;
        }
        choice.Options = names;
        choice.OptionDetails = details;
        choice.Read = () => IndexIn(ids, SavedDevice(input));
        choice.Write = index =>
        {
            if (index < 0 || index >= ids.Count)
                return;
            SaveDevice(input, ids[index]);
            BuildDeviceChoices(input);
            _entryView?.RefreshValues();
        };
        var host = Lumora.Core.Audio.MachineAudioHint.Current;
        choice.ListHint = input && Lumora.Core.Audio.MachineAudioHint.ShowsSettingsHint(host, HasLoopbackDevice(devices), Engine.Current?.AudioSystem?.AudioInputs)
            ? Lumora.Core.Audio.MachineAudioHint.SettingsHint(host)
            : default;
    }

    // multichannel output is Windows-only and other platforms must label it as stereo - xlinka
    private void BuildSpeakerChoice(string path)
    {
        _entries.Add(path, new ListingChoice("speakerlayout", "Settings.Audio.SpeakerLayout".AsLocale("Speakers"))
        {
            Options = new[]
            {
                "Settings.Audio.SpeakerLayout.Auto".AsLocale("Auto").Resolve(),
                "Settings.Audio.SpeakerLayout.Stereo".AsLocale("Stereo").Resolve(),
                "Settings.Audio.SpeakerLayout.Quad".AsLocale("Quad").Resolve(),
                "Settings.Audio.SpeakerLayout.Surround51".AsLocale("5.1").Resolve(),
                "Settings.Audio.SpeakerLayout.Surround71".AsLocale("7.1").Resolve(),
            },
            Read = () => (int)EngineSettings.SpeakerLayout,
            Write = index =>
            {
                if (index < 0 || index > (int)Lumora.Audio.AudioSpeakerSetup.Surround71)
                    return;
                EngineSettings.SpeakerLayout = (Lumora.Audio.AudioSpeakerSetup)index;
                _entryView?.RefreshValues();
            },
            DetailText = Lumora.Core.Audio.AudioSystem.CanPlaySurround
                ? "Settings.Audio.SpeakerLayout.Hint".AsLocale("Auto plays what the output device is set up as in Windows")
                : "Settings.Audio.SpeakerLayout.StereoOnly".AsLocale("Plays in stereo on this system"),
        });
    }

    // listing waits on the system audio service and the drivers lock, seconds while a device arrives, so it all
    // happens off this thread and the page fills in when the new lists are back -xlinka
    private void ReloadAudioDevices()
    {
        var audio = Engine.Current?.AudioSystem;
        if (audio == null)
            return;
        audio.RefreshDevices(() =>
        {
            IReadOnlyList<Lumora.Audio.Wasapi.AudioOutputEndpoint>? outputs = null;
            if (HasStreamDevices)
            {
                try { outputs = Lumora.Audio.Wasapi.WasapiEndpoints.EnumerateOutputs(); }
                catch (Exception) { outputs = null; }
            }
            World?.RunSynchronously(() =>
            {
                if (IsDestroyed)
                    return;
                BuildDeviceChoices(input: true);
                BuildDeviceChoices(input: false);
                BuildStreamDeviceChoices(outputs);
                _entryView?.RefreshValues();
                MarkDirty();
            });
        });
    }

    private static bool HasStreamDevices => HasDesktopWindow && OperatingSystem.IsWindows();

    private void BuildStreamDeviceChoices(IReadOnlyList<Lumora.Audio.Wasapi.AudioOutputEndpoint>? listed = null)
    {
        if (!HasStreamDevices)
            return;

        var outputs = listed ?? Lumora.Audio.Wasapi.WasapiEndpoints.EnumerateOutputs();
        var ids = new List<string> { string.Empty };
        var names = new List<string> { "Settings.Audio.StreamNone".AsLocale("No Stream Device").Resolve() };
        foreach (var output in outputs)
        {
            ids.Add(output.Id);
            names.Add(output.Name);
        }
        string saved = EngineSettings.StreamOutputDevice;
        if (saved.Length > 0 && IndexIn(ids, saved) < 0)
        {
            ids.Add(saved);
            names.Add("Settings.Audio.StreamDeviceUnplugged".AsLocale("Saved device (not here)").Resolve());
        }
        _streamDeviceChoice ??= _entries.Add(AudioPath, new ListingDropdown("streamdevice",
            "Settings.Audio.StreamDevice".AsLocale("Stream Device"))
        {
            Options = names,
            Read = () => IndexIn(ids, EngineSettings.StreamOutputDevice),
            Write = _ => { },
            ListHint = "Settings.Audio.StreamNone.Hint".AsLocale("A virtual audio cable lets a streaming program pick the stream's sound up"),
        });
        _streamDeviceChoice.Options = names;
        _streamDeviceChoice.Read = () => IndexIn(ids, EngineSettings.StreamOutputDevice);
        _streamDeviceChoice.Write = index =>
        {
            if (index < 0 || index >= ids.Count)
                return;
            EngineSettings.StreamOutputDevice = ids[index];
            BuildStreamDeviceChoices();
            _entryView?.RefreshValues();
        };
    }

    private static bool HasDesktopWindow => !Engine.IsMobilePlatform;
    private static bool DrawsOwnScreen => !Engine.IsStandaloneHeadset;

    private void BuildGraphics()
    {
        const string path = "graphics";
        BuildGraphicsPresets();
        _entries.Add(path, new ListingCustom("videomemory", KindVideoMemory, "Settings.Graphics.VideoMemory".AsLocale("Video Memory"))
        {
            DetailText = "Settings.Graphics.VideoMemory.Hint".AsLocale("What the worlds you have open keep on your graphics card right now"),
        });
        if (DrawsOwnScreen)
            Header(path, "Display", "Settings.Graphics.Section.Display".AsLocale("Display"));
        if (HasDesktopWindow)
        {
            Toggle(path, "vsync", "Settings.Graphics.VSync".AsLocale("VSync"), () => EngineSettings.VSync, v => EngineSettings.VSync = v);
            Toggle(path, "fullscreen", "Settings.Graphics.Fullscreen".AsLocale("Fullscreen"), () => EngineSettings.Fullscreen, v => EngineSettings.Fullscreen = v);
        }
        if (DrawsOwnScreen)
        {
            // vertical degrees, what the camera takes
            Slider(path, "fov", "Settings.Graphics.FieldOfView".AsLocale("Field of View"), SettingsCatalog.FieldOfView,
                () => EngineSettings.FieldOfView, v => EngineSettings.FieldOfView = v, v => $"{v:0}°");
            // the Zoom View key's lens as a magnification, scrolling while zoomed moves the zoom row - xlinka
            if (HasDesktopWindow)
            {
                _entries.Add(path, new ListingChoice("viewzoomkey", "Settings.Graphics.ViewZoomKey".AsLocale("Zoom Key"))
                {
                    Options = new[]
                    {
                        "Settings.Graphics.ViewZoomKey.Hold".AsLocale("Hold").Resolve(),
                        "Settings.Graphics.ViewZoomKey.Toggle".AsLocale("Toggle").Resolve(),
                    },
                    Read = () => EngineSettings.ViewZoomToggles ? 1 : 0,
                    Write = index => EngineSettings.ViewZoomToggles = index == 1,
                    DetailText = "Settings.Graphics.ViewZoomKey.Hint".AsLocale("Hold zooms while the key is down, Toggle until you press it again"),
                });
                Slider(path, "viewzoom", "Settings.Graphics.ViewZoom".AsLocale("Zoom"), SettingsCatalog.ViewZoom,
                    () => EngineSettings.ViewZoom, v => EngineSettings.ViewZoom = v, v => $"{v:0.##}x").DetailText =
                    "Settings.Graphics.ViewZoom.Hint".AsLocale("How far Zoom View brings things in each time you press it, under 1x it widens the view instead. Scrolling while zoomed lasts until the zoom ends");
                Toggle(path, "viewzoomkeeps", "Settings.Graphics.ViewZoomKeeps".AsLocale("Keep Scrolled Zoom"),
                    () => EngineSettings.ViewZoomKeeps, v => EngineSettings.ViewZoomKeeps = v,
                    "Settings.Graphics.ViewZoomKeeps.Hint".AsLocale("On, where you scroll to becomes your Zoom and the next press starts there. Off, every press starts at Zoom"));
                Slider(path, "viewzoommin", "Settings.Graphics.ViewZoomMin".AsLocale("Least Zoom"), SettingsCatalog.ViewZoom,
                    () => EngineSettings.ViewZoomMin, v => EngineSettings.ViewZoomMin = v, v => $"{v:0.##}x").DetailText =
                    "Settings.Graphics.ViewZoomMin.Hint".AsLocale("Scrolling out while zoomed stops here, under 1x goes wider than your normal view");
                Slider(path, "viewzoommax", "Settings.Graphics.ViewZoomMax".AsLocale("Most Zoom"), SettingsCatalog.ViewZoom,
                    () => EngineSettings.ViewZoomMax, v => EngineSettings.ViewZoomMax = v, v => $"{v:0.##}x").DetailText =
                    "Settings.Graphics.ViewZoomMax.Hint".AsLocale("Scrolling in while zoomed stops here");
            }
            Slider(path, "fps", "Settings.Graphics.FpsLimit".AsLocale("FPS Limit"), SettingsCatalog.MaxFps,
                () => EngineSettings.MaxFps, v => EngineSettings.MaxFps = (int)v,
                v => v <= 0f ? OffLabel.Resolve() : $"{(int)v}");
        }
        if (HasDesktopWindow)
        {
            // caps the loop while unfocused or minimized, vsync stops throttling there
            Slider(path, "bgfps", "Settings.Graphics.BackgroundFps".AsLocale("Background FPS"), SettingsCatalog.BackgroundFps,
                () => EngineSettings.BackgroundFps, v => EngineSettings.BackgroundFps = (int)v,
                v => v <= 0f ? OffLabel.Resolve() : $"{(int)v}");
            _entries.Add(path, new ListingDropdown("resolution", "Settings.Graphics.Resolution".AsLocale("Resolution"))
            {
                Options = ResolutionOptionLabels(),
                Read = () => ResolutionIndex(EngineSettings.ResolutionHeight),
                Write = index =>
                {
                    var options = EngineSettings.ResolutionHeightOptions;
                    if (index >= 0 && index < options.Length)
                        EngineSettings.ResolutionHeight = options[index];
                },
            });
        }

        if (DrawsOwnScreen || GraphicsPolicy.IsAndroid)
        {
            // 5% steps so the viewport isn't reallocated per pixel of drag. with dynamic resolution on this is the CEILING
            Slider(path, "renderscale", "Settings.Graphics.RenderScale".AsLocale("Render Scale"),
                SettingsCatalog.RenderScale.Min, GraphicsPolicy.MaxRenderScale, SettingsCatalog.RenderScale.Step,
                () => EngineSettings.RenderScale, v => EngineSettings.RenderScale = v, v => $"{v * 100f:0}%");
            if (DrawsOwnScreen)
                Toggle(path, "dynres", "Settings.Graphics.DynamicResolution".AsLocale("Dynamic Resolution"),
                    () => EngineSettings.DynamicResolution, v => EngineSettings.DynamicResolution = v);
        }
        if (HasDesktopWindow)
        {
            // desktop only, does nothing at 100% scale or above. not in a headset, see EngineSettings.Upscaler
            _entries.Add(path, new ListingChoice("upscaler", "Settings.Graphics.Upscaler".AsLocale("Upscaler"))
            {
                Options = new[] { "Bilinear", "FSR 1", "FSR 2" },
                Read = () => EngineSettings.Upscaler,
                Write = index => EngineSettings.Upscaler = index,
            });
        }

        Header(path, "Image", "Settings.Graphics.Section.Image".AsLocale("Image"));
        // every device, a world's grade and effects run on the standalone renderer too
        Toggle(path, "worldpost", "Settings.Graphics.WorldPostProcessing".AsLocale("World Post Processing"),
            () => EngineSettings.WorldPostProcessing, v => EngineSettings.WorldPostProcessing = v,
            "Settings.Graphics.WorldPostProcessing.Hint".AsLocale("Lets a world grade its own colours and lay effects over your view. Off, every world draws plain"));
        if (HasDesktopWindow)
        {
            Slider(path, "bloom", "Settings.Graphics.Bloom".AsLocale("Bloom"), SettingsCatalog.Bloom,
                () => EngineSettings.Bloom, v => EngineSettings.Bloom = v,
                v => v <= 0.001f ? "Off" : $"{v:0.##}");
            // not offered on the standalone renderer
            Slider(path, "ao", "Settings.Graphics.AmbientOcclusion".AsLocale("Ambient Occlusion"), SettingsCatalog.AmbientOcclusion,
                () => EngineSettings.AmbientOcclusion, v => EngineSettings.AmbientOcclusion = v,
                v => v <= 0.001f ? "Off" : $"{v * 100f:0}%");
            // samples per pixel, the strength above stays as it is
            _entries.Add(path, new ListingChoice("aoquality", "Settings.Graphics.AmbientOcclusionQuality".AsLocale("Ambient Occlusion Quality"))
            {
                Options = EngineSettings.EffectQualityOptions,
                Read = () => EngineSettings.AmbientOcclusionQuality,
                Write = index => EngineSettings.AmbientOcclusionQuality = index,
                DetailText = "Settings.Graphics.EffectQuality.Hint".AsLocale("Fewer samples a pixel cost less on the graphics card and look a little noisier"),
            });
            // costs a little more than AO, on by default
            Toggle(path, "ssil", "Settings.Graphics.IndirectLighting".AsLocale("Indirect Lighting"),
                () => EngineSettings.ScreenSpaceIndirectLighting, v => EngineSettings.ScreenSpaceIndirectLighting = v);
            _entries.Add(path, new ListingChoice("ssilquality", "Settings.Graphics.IndirectLightingQuality".AsLocale("Indirect Lighting Quality"))
            {
                Options = EngineSettings.EffectQualityOptions,
                Read = () => EngineSettings.IndirectLightingQuality,
                Write = index => EngineSettings.IndirectLightingQuality = index,
                DetailText = "Settings.Graphics.EffectQuality.Hint".AsLocale("Fewer samples a pixel cost less on the graphics card and look a little noisier"),
            });
            // the eyes of a headset on this pc, the window keeps the four rows above
            Slider(path, "aovr", "Settings.Graphics.AmbientOcclusionVR".AsLocale("Ambient Occlusion (VR)"), SettingsCatalog.AmbientOcclusion,
                () => EngineSettings.AmbientOcclusionVR, v => EngineSettings.AmbientOcclusionVR = v,
                v => v <= 0.001f ? OffLabel.Resolve() : $"{v * 100f:0}%");
            _entries.Add(path, new ListingChoice("aoqualityvr", "Settings.Graphics.AmbientOcclusionQualityVR".AsLocale("Ambient Occlusion Quality (VR)"))
            {
                Options = EngineSettings.EffectQualityOptions,
                Read = () => EngineSettings.AmbientOcclusionQualityVR,
                Write = index => EngineSettings.AmbientOcclusionQualityVR = index,
                DetailText = "Settings.Graphics.EffectQuality.Hint".AsLocale("Fewer samples a pixel cost less on the graphics card and look a little noisier"),
            });
            Toggle(path, "ssilvr", "Settings.Graphics.IndirectLightingVR".AsLocale("Indirect Lighting (VR)"),
                () => EngineSettings.ScreenSpaceIndirectLightingVR, v => EngineSettings.ScreenSpaceIndirectLightingVR = v);
            _entries.Add(path, new ListingChoice("ssilqualityvr", "Settings.Graphics.IndirectLightingQualityVR".AsLocale("Indirect Lighting Quality (VR)"))
            {
                Options = EngineSettings.EffectQualityOptions,
                Read = () => EngineSettings.IndirectLightingQualityVR,
                Write = index => EngineSettings.IndirectLightingQualityVR = index,
                DetailText = "Settings.Graphics.EffectQuality.Hint".AsLocale("Fewer samples a pixel cost less on the graphics card and look a little noisier"),
            });
            // a ray march per pixel and only glossy floors and water show it, off by default
            Toggle(path, "ssr", "Settings.Graphics.ScreenSpaceReflections".AsLocale("Screen Space Reflections"),
                () => EngineSettings.ScreenSpaceReflections, v => EngineSettings.ScreenSpaceReflections = v);
        }
        var aaOptions = Array.FindAll(EngineSettings.AntiAliasingOptions, value => value <= GraphicsPolicy.MaxAntiAliasing);
        if (DrawsOwnScreen)
        {
            _entries.Add(path, new ListingChoice("aa", "Settings.Graphics.AntiAliasing".AsLocale("Anti-Aliasing"))
            {
                Options = Array.ConvertAll(aaOptions, EngineSettings.DescribeAntiAliasing),
                Read = () => Array.IndexOf(aaOptions, EngineSettings.AntiAliasing),
                Write = index =>
                {
                    if (index >= 0 && index < aaOptions.Length)
                        EngineSettings.AntiAliasing = aaOptions[index];
                },
            });
        }
        if (HasDesktopWindow && DrawsOwnScreen || GraphicsPolicy.IsAndroid && Engine.IsStandaloneHeadset)
        {
            // the eyes of a headset on this pc, the window keeps the row above
            _entries.Add(path, new ListingChoice("headsetaa", "Settings.Graphics.HeadsetAntiAliasing".AsLocale("Headset Anti-Aliasing"))
            {
                Options = Array.ConvertAll(aaOptions, EngineSettings.DescribeAntiAliasing),
                Read = () => Array.IndexOf(aaOptions, EngineSettings.HeadsetAntiAliasing),
                Write = index =>
                {
                    if (index >= 0 && index < aaOptions.Length)
                        EngineSettings.HeadsetAntiAliasing = aaOptions[index];
                },
            });
        }
        if (GraphicsPolicy.AllowsFoveation && DrawsOwnScreen)
        {
            _entries.Add(path, new ListingChoice("foveation", "Settings.Graphics.FoveatedRendering".AsLocale("Foveated Rendering"))
            {
                Options = EngineSettings.FoveatedRenderingOptions,
                Read = () => EngineSettings.FoveatedRendering,
                Write = index => EngineSettings.FoveatedRendering = index,
                DetailText = "Settings.Graphics.FoveatedRendering.Hint".AsLocale("The outer part of each eye is shaded in coarser blocks, which costs less. Only on graphics cards that support it"),
            });
        }

        Header(path, "Quality", "Settings.Graphics.Section.Quality".AsLocale("Quality"));
        if (HasDesktopWindow)
        {
            // one of the largest levers on shadow cost. Hard draws point light shadows in two passes instead of six
            _entries.Add(path, new ListingChoice("shadowquality", "Settings.Graphics.ShadowQuality".AsLocale("Shadow Quality"))
            {
                Options = EngineSettings.ShadowQualityOptions,
                Read = () => EngineSettings.ShadowQuality,
                Write = index => EngineSettings.ShadowQuality = index,
            });
        }
        // index over the generated size buckets, not pixels, so a drag only lands on sizes with a variant
        // providers re-resolve live onto the new cap
        var textureOptions = Array.FindAll(EngineSettings.TextureSizeOptions,
            value => GraphicsPolicy.LimitTextureSize(value) == value);
        Slider(path, "texturesize", "Settings.Graphics.MaxTextureSize".AsLocale("Max Texture Size"), 0f, textureOptions.Length - 1, 1f,
            () => Array.IndexOf(textureOptions, EngineSettings.MaxTextureSize),
            v =>
            {
                int index = System.Math.Clamp((int)MathF.Round(v), 0, textureOptions.Length - 1);
                EngineSettings.MaxTextureSize = textureOptions[index];
            },
            v => EngineSettings.DescribeTextureSize(
                textureOptions[System.Math.Clamp((int)MathF.Round(v), 0, textureOptions.Length - 1)]));
        // off stops every probe rendering, removes the cost not just the look. an Always probe is six scene renders per bake
        var reflections = Toggle(path, "reflections", "Settings.Graphics.Reflections".AsLocale("Reflections"),
            () => EngineSettings.ReflectionsEnabled, v => EngineSettings.ReflectionsEnabled = v);
        reflections.Interactable = GraphicsPolicy.AllowsReflectionProbes;
        if (!reflections.Interactable)
            reflections.DetailText = "Settings.Graphics.AndroidReflectionsLocked".AsLocale("Reflection probes are disabled on Android to avoid rendering the scene six extra times per update.");
        // multiplier on every LOD switch distance, above 1 keeps detail further out
        Slider(path, "lodbias", "Settings.Graphics.LodBias".AsLocale("LOD Bias"),
            SettingsCatalog.LodBias.Min, GraphicsPolicy.MaxLodBias, SettingsCatalog.LodBias.Step,
            () => EngineSettings.LodBias, v => EngineSettings.LodBias = v, v => $"{v:0.00}x");
        // screen-space error an imported mesh may show before it drops a LOD. only removes triangles, never objects
        Slider(path, "meshlod", "Settings.Graphics.MeshDetail".AsLocale("Mesh Detail"),
            GraphicsPolicy.MinMeshLodThreshold, SettingsCatalog.MeshLodThreshold.Max, SettingsCatalog.MeshLodThreshold.Step,
            () => EngineSettings.MeshLodThreshold, v => EngineSettings.MeshLodThreshold = v,
            EngineSettings.DescribeMeshLodThreshold);
        Slider(path, "shadowdistance", "Settings.Graphics.ShadowDistance".AsLocale("Shadow Distance"),
            SettingsCatalog.ShadowDistanceScale.Min, GraphicsPolicy.MaxShadowDistanceScale, SettingsCatalog.ShadowDistanceScale.Step,
            () => EngineSettings.ShadowDistanceScale, v => EngineSettings.ShadowDistanceScale = v, v => $"{v:0.00}x");
        Toggle(path, "reducedistantavatars", "Settings.Graphics.ReduceDistantAvatars".AsLocale("Ease Off Distant Avatars"),
            () => EngineSettings.ReduceDistantAvatars, v => EngineSettings.ReduceDistantAvatars = v,
            "Settings.Graphics.ReduceDistantAvatars.Hint".AsLocale("Avatars behind you or far away animate and swing less often"));
        Slider(path, "avatarshadowdistance", "Settings.Graphics.AvatarShadowDistance".AsLocale("Avatar Shadow Distance"), SettingsCatalog.AvatarShadowDistance,
            () => EngineSettings.AvatarShadowDistance, v => EngineSettings.AvatarShadowDistance = v, v => v <= 0f ? "Always" : $"{v:0} m");
        Slider(path, "avatardrawdistance", "Settings.Graphics.AvatarDrawDistance".AsLocale("Avatar Draw Distance"), SettingsCatalog.AvatarDrawDistance,
            () => EngineSettings.AvatarDrawDistance, v => EngineSettings.AvatarDrawDistance = v, v => v <= 0f ? "Always" : $"{v:0} m");
        // past this distance, or beyond the nearest few, an avatar renders as a picture stand-in
        Slider(path, "avatarstandindistance", "Settings.Graphics.AvatarStandInDistance".AsLocale("Avatar Picture Distance"), SettingsCatalog.AvatarStandInDistance,
            () => EngineSettings.AvatarStandInDistance, v => EngineSettings.AvatarStandInDistance = v, v => v <= 0f ? "Never" : $"{v:0} m");
        Slider(path, "avatarfulldetail", "Settings.Graphics.AvatarFullDetailCount".AsLocale("Full Avatars Nearby"), SettingsCatalog.AvatarFullDetailCount,
            () => EngineSettings.AvatarFullDetailCount, v => EngineSettings.AvatarFullDetailCount = (int)MathF.Round(v), v => v <= 0f ? "Everyone" : $"{v:0}");
        // nearest first, past this many only the nameplate stays and the avatar's pictures and meshes are freed
        Slider(path, "avatarsdrawn", "Settings.Graphics.AvatarsDrawn".AsLocale("Avatars Drawn"), SettingsCatalog.AvatarsDrawn,
            () => EngineSettings.AvatarsDrawn, v => EngineSettings.AvatarsDrawn = (int)MathF.Round(v),
            v => v <= 0f ? "Settings.Graphics.AvatarsDrawn.Everyone".AsLocale("Everyone").Resolve() : $"{v:0}");
        // all full detail avatars together nearest first, past it the rest draw simplified
        // off leaves it to memory when short
        Slider(path, "avatarfullmemory", "Settings.Graphics.AvatarFullMemory".AsLocale("Full Avatars Memory"), SettingsCatalog.AvatarFullMemory,
            () => EngineSettings.AvatarFullMemory, v => EngineSettings.AvatarFullMemory = (int)MathF.Round(v),
            v => v <= 0f ? NoCapLabel.Resolve() : Megabytes(v));
        // all simplified avatars together, the farthest past it keep only their nameplate
        // off means only a memory squeeze parks them
        Slider(path, "avatarlightmemory", "Settings.Graphics.AvatarLightMemory".AsLocale("Simplified Avatars Memory"), SettingsCatalog.AvatarFullMemory,
            () => EngineSettings.AvatarLightMemory, v => EngineSettings.AvatarLightMemory = (int)MathF.Round(v),
            v => v <= 0f ? NoCapLabel.Resolve() : Megabytes(v));
        Slider(path, "avatarmemorylimit", "Settings.Graphics.AvatarMemoryLimit".AsLocale("Avatar Memory Limit"), SettingsCatalog.AvatarMemoryLimit,
            () => EngineSettings.AvatarMemoryLimit, v => EngineSettings.AvatarMemoryLimit = (int)MathF.Round(v),
            v => v <= 0f ? "Settings.Graphics.AvatarMemoryLimit.WhenShort".AsLocale("When short").Resolve() : Megabytes(v));
        _entries.Add(path, new ListingChoice("overlimitavatars", "Settings.Graphics.OverLimitAvatars".AsLocale("Avatars Over the Limit"))
        {
            Options = EngineSettings.OverLimitAvatarOptions,
            Read = () => EngineSettings.OverLimitAvatars,
            Write = index => EngineSettings.OverLimitAvatars = index,
            DetailText = "Settings.Graphics.OverLimitAvatars.Hint".AsLocale("An avatar that needs more memory than the limit draws with plain colours and small pictures unless you show it in full"),
        });
        _entries.Add(path, new ListingChoice("othersavatarshaders", "Settings.Graphics.OthersAvatarShaders".AsLocale("Other Avatars' Shaders"))
        {
            Options = EngineSettings.OthersAvatarShaderOptions,
            Read = () => EngineSettings.OthersAvatarShaders,
            Write = index => EngineSettings.OthersAvatarShaders = index,
            DetailText = "Settings.Graphics.OthersAvatarShaders.Hint".AsLocale("Simple draws other people's toon-shaded avatars with plain colours and textures, many times cheaper up close"),
        });
        if (HasDesktopWindow && DrawsOwnScreen)
        {
            // max shadow-casting point/spot lights, nearest and brightest first, the rest light without shadows
            // a world with no more than this many looks as built
            Slider(path, "shadowedlights", "Settings.Graphics.ShadowedLights".AsLocale("Shadowed Lights"), SettingsCatalog.ShadowedLights,
                () => EngineSettings.ShadowedLights, v => EngineSettings.ShadowedLights = (int)MathF.Round(v),
                v => v <= 0f ? OffLabel.Resolve() : $"{(int)MathF.Round(v)}");
            Slider(path, "shadowedlightsvr", "Settings.Graphics.ShadowedLightsVR".AsLocale("Shadowed Lights (VR)"), SettingsCatalog.ShadowedLights,
                () => EngineSettings.ShadowedLightsVR, v => EngineSettings.ShadowedLightsVR = (int)MathF.Round(v),
                v => v <= 0f ? OffLabel.Resolve() : $"{(int)MathF.Round(v)}");
            // every frame keeps nearby lamps re-rendering, a few times a second lets them cache
            Slider(path, "movingshadows", "Settings.Graphics.MovingShadows".AsLocale("Moving Shadows"), SettingsCatalog.MovingShadowRate,
                () => EngineSettings.MovingShadowRate, v => EngineSettings.MovingShadowRate = (int)MathF.Round(v),
                v => v <= 0f
                    ? "Settings.Graphics.MovingShadows.EveryFrame".AsLocale("Every frame").Resolve()
                    : "Settings.Graphics.MovingShadows.Rate".AsLocale("{0} per second", (int)MathF.Round(v)).Resolve());
        }
        if (HasDesktopWindow && DrawsOwnScreen)
        {
            // chosen by Godot at start-up, before any of this exists. standalone builds always draw on the main thread
            Toggle(path, "renderthread", "Settings.Graphics.SeparateRenderThread".AsLocale("Separate Render Thread"),
                () => EngineSettings.SeparateRenderThread, v => EngineSettings.SeparateRenderThread = v,
                "Settings.Graphics.SeparateRenderThread.Hint".AsLocale("Draws each frame on a thread of its own, leaving the game more time per frame, on the desktop and in a headset. Fluids only draw without simulating while it is on. Turn it off if the picture misbehaves; takes effect after a restart"));
        }
    }

    private void BuildMovement()
    {
        const string path = "movement";
        // a headset with no screen has no mouse but still points, so the section and laser row are always there
        Header(path, "Look", "Settings.Movement.Section.Look".AsLocale("Look"));
        if (DrawsOwnScreen)
        {
            Slider(path, "mousesens", "Settings.Movement.MouseSensitivity".AsLocale("Mouse Sensitivity"), SettingsCatalog.MouseSensitivity,
                () => EngineSettings.MouseSensitivity, v => EngineSettings.MouseSensitivity = v, v => $"{v:0.00}x");
            Slider(path, "mousesmooth", "Settings.Movement.MouseSmoothing".AsLocale("Mouse Smoothing"), SettingsCatalog.MouseSmoothing,
                () => EngineSettings.MouseSmoothing, v => EngineSettings.MouseSmoothing = v,
                v => v <= 0.001f ? "Off" : $"{v:0.00}");
            // the key itself is on the controls page with the rest - xlinka
            _entries.Add(path, new ListingChoice("freelookkey", "Settings.Movement.FreeLookKey".AsLocale("Free Look Key"))
            {
                Options = new[]
                {
                    "Settings.Movement.FreeLookKey.Hold".AsLocale("Hold").Resolve(),
                    "Settings.Movement.FreeLookKey.Toggle".AsLocale("Toggle").Resolve(),
                },
                Read = () => EngineSettings.FreeLookToggles ? 1 : 0,
                Write = index => EngineSettings.FreeLookToggles = index == 1,
                DetailText = "Settings.Movement.FreeLookKey.Hint".AsLocale("The mouse turns only your head and view, your body keeps facing the same way. Hold while the key is down, Toggle until you press it again"),
            });
        }
        // read by every VR laser on cast, off = raw controller ray
        Slider(path, "lasersmooth", "Settings.Movement.LaserSmoothing".AsLocale("Laser Steadiness"), SettingsCatalog.LaserSmoothing,
            () => EngineSettings.LaserSmoothing, v => EngineSettings.LaserSmoothing = v,
            v => v <= 0.001f ? "Off" : $"{v:0.00}");

        BuildBodyTracking(path);

        // machine-local, every body this machine works out reads it. steadier tracked parts for a little lag
        Header(path, "Trackers", "Settings.Movement.Section.TrackerSmoothing".AsLocale("Tracker Smoothing"));
        Func<float, string> steadied = v => v <= 0.001f ? "Settings.Movement.TrackerSmoothing.Off".AsLocale("Off").Resolve() : $"{v:0.00}";
        Slider(path, "smoothhands", "Settings.Movement.TrackerSmoothing.Hands".AsLocale("Hands"), SettingsCatalog.TrackerSmoothing,
            () => EngineSettings.TrackerSmoothingHands, v => EngineSettings.TrackerSmoothingHands = v, steadied);
        Slider(path, "smoothhips", "Settings.Movement.TrackerSmoothing.Hips".AsLocale("Hips"), SettingsCatalog.TrackerSmoothing,
            () => EngineSettings.TrackerSmoothingHips, v => EngineSettings.TrackerSmoothingHips = v, steadied);
        Slider(path, "smoothfeet", "Settings.Movement.TrackerSmoothing.Feet".AsLocale("Feet"), SettingsCatalog.TrackerSmoothing,
            () => EngineSettings.TrackerSmoothingFeet, v => EngineSettings.TrackerSmoothingFeet = v, steadied);
        Slider(path, "smoothother", "Settings.Movement.TrackerSmoothing.Other".AsLocale("Chest, Elbows and Knees"), SettingsCatalog.TrackerSmoothing,
            () => EngineSettings.TrackerSmoothingOther, v => EngineSettings.TrackerSmoothingOther = v, steadied);

        Header(path, "Locomotion", "Settings.Movement.Section.Locomotion".AsLocale("Locomotion"));
        _entries.Add(path, new ListingCustom("locomotion", KindLocomotion, "Settings.Movement.Mode".AsLocale("Mode")));
        // read live by walk and noclip. desktop only has the view direction and ignores it
        var direction = ListingChoice.FromEnum<MovementDirection>("movedirection", "Settings.Movement.Direction".AsLocale("Direction"),
            () => EngineSettings.MovementDirection, v => EngineSettings.MovementDirection = v);
        direction.DetailText = "Settings.Movement.Direction.Hint".AsLocale("In VR, move where you look or where the hand on the move stick points");
        _entries.Add(path, direction);
        // written straight into the stick's own bindings, so these rows and the controls screen never disagree.
        // a stick set up there as none of these lights no pill
        StickRow(path, "leftstick", "Settings.Movement.LeftStick".AsLocale("Left Stick"), Input.Chirality.Left,
            "Settings.Movement.LeftStick.Hint".AsLocale("Walk with either stick or both. Walk and Turn turns when the stick goes sideways"));
        StickRow(path, "rightstick", "Settings.Movement.RightStick".AsLocale("Right Stick"), Input.Chirality.Right,
            "Settings.Movement.RightStick.Hint".AsLocale("Turn Only flies up and down in noclip with forward and back"));
        Toggle(path, "freehandtank", "Settings.Movement.FreeHandTankControls".AsLocale("Tank controls with one free hand"),
            () => EngineSettings.FreeHandTankControls, v => EngineSettings.FreeHandTankControls = v,
            "Settings.Movement.FreeHandTankControls.Hint".AsLocale("In VR, use the free stick to walk forward/back and turn while the other hand holds an object with its laser or uses a tool with Secondary. Center the free stick to start."));
        Toggle(path, "busyhandsstill", "Settings.Movement.StillWithBothHandsBusy".AsLocale("No stick movement with both hands busy"),
            () => EngineSettings.StillWithBothHandsBusy, v => EngineSettings.StillWithBothHandsBusy = v,
            "Settings.Movement.StillWithBothHandsBusy.Hint".AsLocale("In VR, neither stick walks, turns or flies while both hands hold an object with their laser or use a tool with Secondary."));
        Slider(path, "noclip", "Settings.Movement.NoclipSpeed".AsLocale("Noclip Speed"), SettingsCatalog.NoclipSpeed,
            () => EngineSettings.NoclipSpeed, v => EngineSettings.NoclipSpeed = v, v => $"{v:0.#} m/s");

        Header(path, "Turning", "Settings.Movement.Section.Turning".AsLocale("Turning"));
        _entries.Add(path, ListingChoice.FromEnum<EngineSettings.TurnStyle>("turnmode", "Settings.Movement.TurnStyle".AsLocale("Turn Style"),
            () => EngineSettings.TurnMode, v => EngineSettings.TurnMode = v));
        // only one of these two is live at a time, the idle one greys out so the list doesn't reflow
        var snap = Slider(path, "snapangle", "Settings.Movement.SnapAngle".AsLocale("Snap Angle"), SettingsCatalog.SnapTurnAngle,
            () => EngineSettings.SnapTurnAngle, v => EngineSettings.SnapTurnAngle = v, v => $"{v:0}°");
        snap.Tag = EngineSettings.TurnStyle.Snap;
        var smooth = Slider(path, "smoothspeed", "Settings.Movement.SmoothTurnSpeed".AsLocale("Smooth Turn Speed"), SettingsCatalog.SmoothTurnSpeed,
            () => EngineSettings.SmoothTurnSpeed, v => EngineSettings.SmoothTurnSpeed = v, v => $"{v:0}°/s");
        smooth.Tag = EngineSettings.TurnStyle.Smooth;
    }

    private static readonly StickRole[] StickRoleOrder =
        { StickRole.WalkAndStrafe, StickRole.WalkAndTurn, StickRole.TurnOnly, StickRole.WalkOnly };

    private void StickRow(string path, string key, LocaleText label, Input.Chirality side, LocaleText hint)
    {
        _entries.Add(path, new ListingChoice(key, label)
        {
            Options = new[]
            {
                "Settings.Movement.Stick.WalkAndStrafe".AsLocale("Walk and Strafe").Resolve(),
                "Settings.Movement.Stick.WalkAndTurn".AsLocale("Walk and Turn").Resolve(),
                "Settings.Movement.Stick.TurnOnly".AsLocale("Turn Only").Resolve(),
                "Settings.Movement.Stick.WalkOnly".AsLocale("Walk Only").Resolve(),
            },
            Read = () => Engine.Current?.InputInterface?.Actions is { } map
                ? Array.IndexOf(StickRoleOrder, map.ReadStickRole(side))
                : -1,
            Write = index =>
            {
                var map = Engine.Current?.InputInterface?.Actions;
                if (map == null || index < 0 || index >= StickRoleOrder.Length)
                    return;
                map.SetStickRole(side, StickRoleOrder[index]);
                PersistBindings();
                _entryView?.RefreshValues();
            },
            DetailText = hint,
        });
    }

    private void AddFontPath(string path, bool cjk)
    {
        var label = cjk ? "Settings.Interface.FallbackFontCjk".AsLocale("Fallback font (CJK)")
                        : "Settings.Interface.FallbackFont".AsLocale("Fallback font");
        var hint = cjk ? "Settings.Interface.FallbackFontCjk.Hint".AsLocale("Tried first for missing Chinese, Japanese and Korean characters. Clear for automatic selection.")
                       : "Settings.Interface.FallbackFont.Hint".AsLocale("Local font path for missing characters. Clear to use system fonts.");
        ListingTextField field = null!;
        field = new ListingTextField(cjk ? "fallbackfontcjk" : "fallbackfont", label)
        {
            Kind = DesktopFileDialogs != null ? KindFontPath : string.Empty,
            DetailText = hint,
            MaxLength = 4096,
            Placeholder = "Settings.Interface.FontAuto".AsLocale("Automatic").Resolve(),
            Read = () => cjk ? FontFallback.Selected.Cjk : FontFallback.Selected.General,
            Write = Apply,
        };
        _entries.Add(path, field);

        void Apply(string value)
        {
            field.DetailText = FontFallback.TrySetPath(cjk, value) ? hint :
                "Settings.Interface.FontInvalid".AsLocale("Choose a readable local TTF, OTF, TTC or OTC font with outlines.");
            MarkDirty();
        }
    }

    private void BrowseFont(ListingTextField field)
    {
        if (DesktopFileDialogs?.PickOpen(field.Label, FolderOf(field.Read()), "*.ttf,*.otf,*.ttc,*.otc;Fonts",
            OnThisWorld(file =>
            {
                field.Write(file);
                _entryView?.RefreshValues();
            })) != true)
        {
            field.DetailText = "Settings.Interface.FontPickerUnavailable".AsLocale("File picker unavailable. Enter the full path to a local font.");
            _entryView?.RefreshValues();
        }
    }

    private void BuildInterface()
    {
        const string path = "interface";
        _entries.Add(path, BuildLanguageChoice());
        // General's Height label reads it, the value stays in metres
        Toggle(path, "imperialunits", "Settings.Interface.ImperialUnits".AsLocale("Imperial Units"),
            () => EngineSettings.ImperialUnits, v => EngineSettings.ImperialUnits = v,
            "Settings.Interface.ImperialUnits.Hint".AsLocale("Feet and inches instead of metres"));
        Slider(path, "scrollspeed", "Settings.Interface.ScrollSpeed".AsLocale("Scroll Speed"), SettingsCatalog.ScrollSpeed,
            () => EngineSettings.ScrollSpeed, v => EngineSettings.ScrollSpeed = v, v => $"{v:0.00}x").DetailText =
            "Settings.Interface.ScrollSpeed.Hint".AsLocale("How far lists and panels move for each wheel notch, stick push or touchpad swipe");

        Header(path, "Fonts", "Settings.Interface.Section.Fonts".AsLocale("Fonts"));
        AddFontPath(path, cjk: false);
        AddFontPath(path, cjk: true);

        Header(path, "Hotbar", "Settings.Interface.Section.Hotbar".AsLocale("Hotbar"));
        _hotbarPositionChoice = _entries.Add(path, new ListingChoice("hotbarposition", "Settings.Interface.HotbarPosition".AsLocale("Position"))
        {
            Options = Array.Empty<string>(),
            Read = () => (int)EngineSettings.HotbarPosition,
            Write = index =>
            {
                EngineSettings.HotbarPosition = (EngineSettings.HotbarEdge)index;
                RefreshHotbarChoices();
                _entryView?.RefreshValues();
            },
        });
        _hotbarAlignmentChoice = _entries.Add(path, new ListingChoice("hotbaralignment", "Settings.Interface.HotbarAlignment".AsLocale("Alignment"))
        {
            Options = Array.Empty<string>(),
            Read = () => (int)EngineSettings.HotbarAlign,
            Write = index => EngineSettings.HotbarAlign = (EngineSettings.HotbarAlignment)index,
        });
        RefreshHotbarChoices(force: true);
        Slider(path, "hotbarspacing", "Settings.Interface.HotbarSpacing".AsLocale("Icon Spacing"), SettingsCatalog.HotbarSpacing,
            () => EngineSettings.HotbarSpacing, v => EngineSettings.HotbarSpacing = v, v => $"{v:0} px");

        Header(path, "Editing", "Settings.Interface.Section.Editing".AsLocale("Editing"));
        _entries.Add(path, new ListingChoice("gizmocontrols", "Settings.Interface.GizmoControls".AsLocale("Gizmo controls"))
        {
            Options = new[]
            {
                "Settings.Interface.GizmoControls.Menu".AsLocale("Context Menu").Resolve(),
                "Settings.Interface.GizmoControls.Cubes".AsLocale("Cubes").Resolve(),
                "Settings.Interface.GizmoControls.All".AsLocale("All Gizmo").Resolve(),
            },
            Read = () => (int)EngineSettings.GizmoControls,
            Write = index => EngineSettings.GizmoControls = (EngineSettings.GizmoControlStyle)index,
            DetailText = "Settings.Interface.GizmoControls.Hint".AsLocale(
                "Choose modes in the menu, use floating cubes, or grab move, rotate and scale handles together"),
        });

        Header(path, "ContextMenu", "Settings.Interface.Section.ContextMenu".AsLocale("Context Menu"));
        // the screen size on anything that draws its own screen, the headset size on anything a headset can plug into
        if (!Engine.IsStandaloneHeadset)
        {
            Slider(path, "contextmenusize", "Settings.Interface.ContextMenuSize".AsLocale("Size"), SettingsCatalog.ContextMenuSize,
                () => EngineSettings.ContextMenuSize, v => EngineSettings.ContextMenuSize = v, v => $"{v * 100f:0}%").DetailText =
                "Settings.Interface.ContextMenuSize.Hint".AsLocale("How big the menu shows on screen, the same at any field of view or zoom");
        }
        if (!Engine.IsHandheld)
        {
            Slider(path, "contextmenusizevr", "Settings.Interface.ContextMenuSizeVR".AsLocale("Size (VR)"), SettingsCatalog.ContextMenuSize,
                () => EngineSettings.ContextMenuSizeVR, v => EngineSettings.ContextMenuSizeVR = v, v => $"{v * 100f:0}%").DetailText =
                "Settings.Interface.ContextMenuSizeVR.Hint".AsLocale("How big the menu opens at your hand in a headset");
        }
        Slider(path, "contextmenuitems", "Settings.Interface.ContextMenuItems".AsLocale("Items per Page"), SettingsCatalog.ContextMenuItems,
            () => EngineSettings.ContextMenuItems, v => EngineSettings.ContextMenuItems = (int)MathF.Round(v), v => $"{(int)MathF.Round(v)}").DetailText =
            "Settings.Interface.ContextMenuItems.Hint".AsLocale("Most items on one ring before the menu splits them into pages");

        Header(path, "Photos", "Settings.Interface.Section.Photos".AsLocale("Photos"));
        Toggle(path, "handframe", "Settings.Photos.HandFrame".AsLocale("Hand Viewfinder"),
            () => EngineSettings.HandFrame, v => EngineSettings.HandFrame = v,
            "Settings.Photos.HandFrame.Hint".AsLocale("An L with the left hand, index up, opens a viewfinder; the right trigger takes the photo"));
        _entries.Add(path, new ListingChoice("photosize", "Settings.Photos.Size".AsLocale("Photo Size"))
        {
            Options = new[] { "1920 x 1080", "2560 x 1440", "3840 x 2160" },
            Read = () => EngineSettings.PhotoSize,
            Write = index => EngineSettings.PhotoSize = index,
        });
        _entries.Add(path, new ListingChoice("photoformat", "Settings.Photos.Format".AsLocale("Photo Format"))
        {
            Options = new[] { "WebP", "PNG", "JPG" },
            Read = () => (int)EngineSettings.PhotoEncoding,
            Write = index => EngineSettings.PhotoEncoding = (Lumora.Core.Assets.ImageEncoding)index,
        });
        Slider(path, "phototimer", "Settings.Photos.Timer".AsLocale("Timer"), SettingsCatalog.PhotoTimerSeconds,
            () => EngineSettings.PhotoTimerSeconds, v => EngineSettings.PhotoTimerSeconds = v, v => $"{v:0} s");
        Toggle(path, "photosinventory", "Settings.Photos.ToInventory".AsLocale("Save Photos to Inventory"),
            () => EngineSettings.PhotosToInventory, v => EngineSettings.PhotosToInventory = v,
            "Settings.Photos.ToInventory.Hint".AsLocale("Every photo also goes into the Photos folder of your inventory"));
        Toggle(path, "showcapture", "Settings.Photos.ShowCapture".AsLocale("Show When I'm Recording"),
            () => EngineSettings.ShowCapture, v => EngineSettings.ShowCapture = v,
            "Settings.Photos.ShowCapture.Hint".AsLocale("Others see REC or LIVE over your name while OBS records or streams"));

        Header(path, "Reticle", "Settings.Interface.Section.Reticle".AsLocale("Reticle"));
        // desktop cursor reads these via InterfaceSettings, same fields, a change repaints the cursor next frame
        _entries.Add(path, ListingChoice.FromEnum<EngineSettings.ReticleShape>("reticlestyle", "Settings.Interface.ReticleStyle".AsLocale("Style"),
            () => EngineSettings.ReticleStyle, v => EngineSettings.ReticleStyle = v));
        var size = Slider(path, "reticlesize", "Settings.Interface.ReticleSize".AsLocale("Size"), SettingsCatalog.ReticleSize,
            () => EngineSettings.ReticleSize, v => EngineSettings.ReticleSize = v, v => $"{v:0} px");
        size.Tag = "reticle";
        var thickness = Slider(path, "reticlethickness", "Settings.Interface.ReticleThickness".AsLocale("Thickness"), SettingsCatalog.ReticleThickness,
            () => EngineSettings.ReticleThickness, v => EngineSettings.ReticleThickness = v, v => $"{v:0.#} px");
        thickness.Tag = "reticle";

        Header(path, "Tooltips", "Settings.Interface.Section.Tooltips".AsLocale("Tooltips"));
        // laser draws the label beside its cursor, from the hovered target's name
        Toggle(path, "tooltips", "Settings.Interface.Tooltips".AsLocale("Show Tooltips"),
            () => EngineSettings.Tooltips, v => EngineSettings.Tooltips = v);
        _tooltipDelayRow = Slider(path, "tooltipdelay", "Settings.Interface.TooltipDelay".AsLocale("Tooltip Delay"), SettingsCatalog.TooltipDelay,
            () => EngineSettings.TooltipDelay, v => EngineSettings.TooltipDelay = v, v => $"{v:0.0} s");

        Header(path, "People", "Settings.Interface.Section.People".AsLocale("People"));
        _entries.Add(path, new ListingChoice("nameplates", "Settings.Interface.Nameplates".AsLocale("Nameplates"))
        {
            Options = new[]
            {
                "Settings.Interface.Nameplates.ShowAll".AsLocale("Show All").Resolve(),
                "Settings.Interface.Nameplates.HideAll".AsLocale("Hide All").Resolve(),
                "Settings.Interface.Nameplates.HideFriends".AsLocale("Hide Friends").Resolve(),
                "Settings.Interface.Nameplates.HideNonFriends".AsLocale("Hide Non-Friends").Resolve(),
            },
            Read = () => (int)EngineSettings.Nameplates,
            Write = index => EngineSettings.Nameplates = (EngineSettings.NameplateVisibilityMode)index,
            DetailText = "Settings.Interface.Nameplates.Hint".AsLocale("Changes only your view. Chat bubbles use their own setting."),
        });
        Toggle(path, "avatararrival", "Settings.Interface.AvatarArrival".AsLocale("Avatar Arrival"),
            () => EngineSettings.AvatarArrival, v => EngineSettings.AvatarArrival = v,
            "Settings.Interface.AvatarArrival.Hint".AsLocale("Show a glowing stand-in with progress while someone's avatar loads"));

        Header(path, "Chat", "Settings.Interface.Section.Chat".AsLocale("Chat"));
        Toggle(path, "chatbubbles", "Settings.Interface.ChatBubbles".AsLocale("Show Chat Bubbles"),
            () => EngineSettings.ShowChatBubbles, v => EngineSettings.ShowChatBubbles = v,
            "Settings.Interface.ChatBubbles.Hint".AsLocale("A bubble beside someone's head while they type and after they send"));
        Toggle(path, "desktopchat", "Settings.Interface.DesktopChat".AsLocale("Show Chat Box on Desktop"),
            () => EngineSettings.ShowDesktopChat, v => EngineSettings.ShowDesktopChat = v,
            "Settings.Interface.DesktopChat.Hint".AsLocale("New lines show in the bottom left corner for a while. Off, it only shows while you type"));
        // same machines as the face tracker ports, phones have no programs to talk to
        if (HasDesktopWindow)
        {
            Toggle(path, "chatosc", "Settings.Interface.ChatOsc".AsLocale("Chat Over OSC"),
                () => EngineSettings.ChatOsc, v => EngineSettings.ChatOsc = v,
                "Settings.Interface.ChatOsc.Hint".AsLocale("For text to speech and helper programs on this computer. They type for you on /lumora/chat/input and /lumora/chat/typing, and hear your own lines on /lumora/chat/sent"));
            _entries.Add(path, new ListingTextField("chatoscport", "Settings.Interface.ChatOscPort".AsLocale("Chat OSC Port"))
            {
                DetailText = "Settings.Interface.ChatOscPort.Hint".AsLocale("Programs send here. Only this computer is heard"),
                Placeholder = SettingsCatalog.DefaultChatOscPort.ToString(),
                MaxLength = 5,
                Read = () => EngineSettings.ChatOscPort.ToString(),
                Write = text => WritePort(text, SettingsCatalog.DefaultChatOscPort, port => EngineSettings.ChatOscPort = port),
            });
            _entries.Add(path, new ListingTextField("chatoscreplyport", "Settings.Interface.ChatOscReplyPort".AsLocale("Chat OSC Reply Port"))
            {
                DetailText = "Settings.Interface.ChatOscReplyPort.Hint".AsLocale("Your sent lines go to this port on this computer"),
                Placeholder = SettingsCatalog.DefaultChatOscReplyPort.ToString(),
                MaxLength = 5,
                Read = () => EngineSettings.ChatOscReplyPort.ToString(),
                Write = text => WritePort(text, SettingsCatalog.DefaultChatOscReplyPort, port => EngineSettings.ChatOscReplyPort = port),
            });
        }

        Header(path, "Notifications", "Settings.Interface.Section.Notifications".AsLocale("Notifications"));
        Toggle(path, "noticejoins", "Settings.Interface.NoticeJoins".AsLocale("People Joining"),
            () => EngineSettings.NoticeJoins, v => EngineSettings.NoticeJoins = v,
            "Settings.Interface.NoticeJoins.Hint".AsLocale("A notice when someone comes into the world you're in"));
        Toggle(path, "noticeleaves", "Settings.Interface.NoticeLeaves".AsLocale("People Leaving"),
            () => EngineSettings.NoticeLeaves, v => EngineSettings.NoticeLeaves = v,
            "Settings.Interface.NoticeLeaves.Hint".AsLocale("A notice when someone leaves the world you're in"));
        Toggle(path, "noticefriendsonline", "Settings.Interface.NoticeFriendsOnline".AsLocale("Friends Coming Online"),
            () => EngineSettings.NoticeFriendsOnline, v => EngineSettings.NoticeFriendsOnline = v,
            "Settings.Interface.NoticeFriendsOnline.Hint".AsLocale("A notice when a friend comes online"));
        // the mute key notice is a corner one, so a standalone headset never shows it
        if (!Engine.IsStandaloneHeadset)
            Toggle(path, "noticemute", "Settings.Interface.NoticeMute".AsLocale("Mute Key"),
                () => EngineSettings.NoticeMute, v => EngineSettings.NoticeMute = v,
                "Settings.Interface.NoticeMute.Hint".AsLocale("A short notice in the corner when the mute key turns your microphone off or on"));
        Toggle(path, "noticesoundmessages", "Settings.Interface.NoticeSoundMessages".AsLocale("Message Sound"),
            () => EngineSettings.NoticeSoundMessages, v => EngineSettings.NoticeSoundMessages = v,
            "Settings.Interface.NoticeSoundMessages.Hint".AsLocale("A soft chime with each message notice, at the UI volume"));
        Toggle(path, "noticesoundinvites", "Settings.Interface.NoticeSoundInvites".AsLocale("Invite Sound"),
            () => EngineSettings.NoticeSoundInvites, v => EngineSettings.NoticeSoundInvites = v,
            "Settings.Interface.NoticeSoundInvites.Hint".AsLocale("A chime when someone invites you, at the UI volume"));
        Toggle(path, "noticesoundjoins", "Settings.Interface.NoticeSoundJoins".AsLocale("Join and Leave Sound"),
            () => EngineSettings.NoticeSoundJoins, v => EngineSettings.NoticeSoundJoins = v,
            "Settings.Interface.NoticeSoundJoins.Hint".AsLocale("A soft rising chime when people join and a falling one when they leave"));
        Toggle(path, "noticesoundonline", "Settings.Interface.NoticeSoundOnline".AsLocale("Friend Online Sound"),
            () => EngineSettings.NoticeSoundOnline, v => EngineSettings.NoticeSoundOnline = v,
            "Settings.Interface.NoticeSoundOnline.Hint".AsLocale("A chime when a friend comes online, at the UI volume"));
        Toggle(path, "noticesoundmute", "Settings.Interface.NoticeSoundMute".AsLocale("Mute Sound"),
            () => EngineSettings.NoticeSoundMute, v => EngineSettings.NoticeSoundMute = v,
            "Settings.Interface.NoticeSoundMute.Hint".AsLocale("A low falling tone when the mute key mutes you and a rising one when it unmutes, at the UI volume"));
        // a headset shows notices in front of you, only a screen has corners
        if (!Engine.IsStandaloneHeadset)
        {
            _entries.Add(path, new ListingChoice("noticecorner", "Settings.Interface.NoticeCorner".AsLocale("Corner"))
            {
                Options = new[]
                {
                    "Settings.Interface.NoticeCorner.BottomRight".AsLocale("Bottom right").Resolve(),
                    "Settings.Interface.NoticeCorner.BottomLeft".AsLocale("Bottom left").Resolve(),
                    "Settings.Interface.NoticeCorner.TopRight".AsLocale("Top right").Resolve(),
                    "Settings.Interface.NoticeCorner.TopLeft".AsLocale("Top left").Resolve(),
                },
                Read = () => SettingsCatalog.NoticeCorner.IndexOf(EngineSettings.NoticeCorner),
                Write = index => EngineSettings.NoticeCorner = SettingsCatalog.NoticeCorner.At(index),
                DetailText = "Settings.Interface.NoticeCorner.Hint".AsLocale("Where notices stack on the screen. A headset shows them in front of you"),
            });
        }

        Header(path, "Dashboard", "Settings.Interface.Section.Dashboard".AsLocale("Dashboard"));
        _entries.Add(path, ModeChoice());
        // the dash on a screen, a headset sizes its panel by stretching it
        if (DrawsOwnScreen)
        {
            Slider(path, "uisize", "Settings.Interface.UiSize".AsLocale("UI Size"), SettingsCatalog.UiSize,
                () => EngineSettings.UiSize, v => EngineSettings.UiSize = v, v => $"{v * 100f:0}%").DetailText =
                "Settings.Interface.UiSize.Hint".AsLocale("How big the dashboard's text and buttons show on screen. 100% is the size this screen starts at, a narrow screen stops growing where the dashboard would no longer fit. Each device keeps its own");
        }
        // freeform leaves the panel where you put it, not pinned to the view. VR only, desktop is window-projected
        Toggle(path, "freeform", "Settings.Interface.Freeform".AsLocale("Freeform"),
            () => UserspaceDashboard.LocalInstance?.Freeform.Value ?? false,
            v => UserspaceDashboard.LocalInstance?.SetFreeform(v),
            "Settings.Interface.Freeform.Hint".AsLocale("Stays where you put it"));
        // edit mode raises every widget panel's grab above its canvas so it can be picked up, off gives clicks back
        // to the canvas
        Toggle(path, "editwidgets", "Settings.Interface.EditWidgets".AsLocale("Edit Widgets"),
            () => WidgetPanel.EditMode, v => WidgetPanel.EditMode = v,
            "Settings.Interface.EditWidgets.Hint".AsLocale("Grab widgets to move them"));
    }

    // CONTROLS
    // bindings save on change not on exit, a remap of the key that reaches this screen cant be undone otherwise -xlinka
    private void BuildControls()
    {
        const string path = "controls";
        var map = Engine.Current?.InputInterface?.Actions;

        Header(path, "Devices", "Settings.Controls.Section.Devices".AsLocale("Devices"));
        _entries.Add(path, new ListingChoice("primaryhand", "Settings.Controls.PrimaryHand".AsLocale("Primary hand"))
        {
            Options = new[]
            {
                "Settings.Controls.PrimaryHand.Left".AsLocale("Left").Resolve(),
                "Settings.Controls.PrimaryHand.Right".AsLocale("Right").Resolve(),
            },
            Read = () => EngineSettings.PrimaryHand == Input.Chirality.Left ? 0 : 1,
            Write = index => EngineSettings.PrimaryHand = index == 0 ? Input.Chirality.Left : Input.Chirality.Right,
            DetailText = "Settings.Controls.PrimaryHand.Hint".AsLocale("The hand you lead with, which menus and world scripts can ask about"),
        });
        // read by each hand as its grip closes in VR, the laser grab never reads it
        var grab = ListingChoice.FromEnum<HandGrabMode>("handgrab", "Settings.Controls.HandGrab".AsLocale("Hand grab"),
            () => EngineSettings.HandGrabMode, v => EngineSettings.HandGrabMode = v);
        grab.Options = new[]
        {
            "Settings.Controls.HandGrab.Palm".AsLocale("Palm").Resolve(),
            "Settings.Controls.HandGrab.Pinch".AsLocale("Pinch").Resolve(),
            "Settings.Controls.HandGrab.Auto".AsLocale("Auto").Resolve(),
            "Settings.Controls.HandGrab.Off".AsLocale("Off").Resolve(),
        };
        grab.DetailText = "Settings.Controls.HandGrab.Hint".AsLocale("Palm takes everything in reach, Pinch only the nearest thing, Auto pinches with the hand on its side, Off leaves grabbing to the laser");
        _entries.Add(path, grab);
        // scales every haptic pulse, off sends none
        Slider(path, "haptics", "Settings.Controls.Haptics".AsLocale("Haptics"), SettingsCatalog.HapticsStrength,
            () => EngineSettings.HapticsStrength, v => EngineSettings.HapticsStrength = v,
            v => v <= 0.001f ? "Off" : $"{v * 100f:0}%");
        // read by the controller latch, a phone has no grip -xlinka
        if (!Engine.IsHandheld)
        {
            Slider(path, "grippressure", "Settings.Controls.GripPressure".AsLocale("Grip Pressure"), SettingsCatalog.GripPressure,
                () => EngineSettings.GripPressure, v => EngineSettings.GripPressure = v, v => $"{v * 100f:0}%").DetailText =
                "Settings.Controls.GripPressure.Hint".AsLocale("How hard you squeeze before the grip grabs. Force sensing grips read the squeeze, others how far the grip is pulled");
        }
        _entries.Add(path, new ListingLabel("pad", "Settings.Controls.Gamepad".AsLocale("Gamepad"), DescribePad));
        // pad look stick on a screen only, a headset turns with its own stick and Turn
        if (DrawsOwnScreen)
        {
            Slider(path, "sticklook", "Settings.Controls.StickLookSpeed".AsLocale("Stick Look Speed"), SettingsCatalog.StickLookSpeed,
                () => EngineSettings.StickLookSpeed, v => EngineSettings.StickLookSpeed = v, v => $"{v:0.00}x");
            Toggle(path, "invertsticklook", "Settings.Controls.InvertStickLook".AsLocale("Invert Stick Look"),
                () => EngineSettings.InvertStickLook, v => EngineSettings.InvertStickLook = v,
                "Settings.Controls.InvertStickLook.Hint".AsLocale("Push the look stick up to look down"));
        }
        _entries.Add(path, new ListingLabel("lastinput", "Settings.Controls.LastInput".AsLocale("Last input"), DescribeLastInput));
        _entries.Add(path, new ListingAction("resetall", "Settings.Controls.ResetAll".AsLocale("Every control back to stock"))
        {
            Invoke = ResetAllBindings,
            ButtonLabel = "Settings.Controls.ResetAllButton".AsLocale("Reset All"),
            Destructive = true,
        });
        _entries.Add(path, new ListingLabel("status", "Settings.Controls.Status".AsLocale("Status"), () => _controlsStatus.Resolve()));

        if (map == null)
            return;

        foreach (var set in map.Sets)
        {
            bool wroteHeader = false;
            foreach (var action in set.Actions)
            {
                if (!action.Rebindable)
                    continue;
                if (!wroteHeader)
                {
                    // set labels come from the action map, code-owned and not translated
                    Header(path, set.Label, set.Label);
                    wroteHeader = true;
                }
                _entries.Add(path, new ListingCustom("bind." + set.Label + "." + action.Name, KindBinding, action.Label)
                {
                    Tag = action,
                });
            }
        }
    }

    // ENTRY HELPERS

    // keyed on id not label, a language change would make every row read as new to the reconcile -xlinka
    private void Header(string path, string id, LocaleText label)
        => _entries.Add(path, new ListingHeader(path + ".h." + id, label));

    private ListingToggle Toggle(string path, string key, LocaleText label, Func<bool> read, Action<bool> write,
        LocaleText hint = default)
        => _entries.Add(path, new ListingToggle(key, label) { Read = read, Write = write, DetailText = hint });

    // bounded settings use this, so a row can't offer a narrower span than the engine accepts -xlinka
    private ListingSlider Slider(string path, string key, LocaleText label, in SettingRange range,
        Func<float> read, Action<float> write, Func<float, string> format)
        => Slider(path, key, label, range.Min, range.Max, range.Step, read, write, format);

    private ListingSlider Slider(string path, string key, LocaleText label, float min, float max, float step,
        Func<float> read, Action<float> write, Func<float, string> format)
        => _entries.Add(path, new ListingSlider(key, label)
        {
            Min = min,
            Max = max,
            Step = step,
            Read = read,
            Write = write,
            Format = format,
        });

    // rounded to whole inches before the split so 1.80 m reads 5 ft 11 in, never 5 ft 12 in
    private static string DescribeHeight(float metres) => BodyHeight.Describe(metres);

    private void MeasureHeight() => HeightPanel.Open(Slot, firstRun: false, measureAtOnce: true);

    private static ListingDropdown BuildLanguageChoice()
    {
        var available = LocaleManager.Available;
        var codes = new List<string>(available.Count);
        var names = new List<string>(available.Count);
        for (int i = 0; i < available.Count; i++)
        {
            codes.Add(available[i].Code);
            names.Add(available[i].NativeName);
        }
        return new ListingDropdown("language", "Settings.Interface.Language".AsLocale("Language"))
        {
            Options = names,
            Read = () => LocaleManager.IndexOf(LocaleManager.CurrentLocale),
            Write = index =>
            {
                if (index >= 0 && index < codes.Count)
                    LocaleManager.SetLocale(codes[index]);
            },
        };
    }

    private static string[] ResolutionOptionLabels()
    {
        var options = EngineSettings.ResolutionHeightOptions;
        var labels = new string[options.Length];
        for (int i = 0; i < options.Length; i++)
            labels[i] = EngineSettings.DescribeResolutionHeight(options[i]);
        return labels;
    }

    private static int ResolutionIndex(int height)
    {
        var options = EngineSettings.ResolutionHeightOptions;
        for (int i = 0; i < options.Length; i++)
        {
            if (options[i] == height)
                return i;
        }
        return 0;
    }

    private void RefreshHotbarChoices(bool force = false)
    {
        if (_hotbarPositionChoice == null || _hotbarAlignmentChoice == null)
            return;
        bool vertical = EngineSettings.HotbarPosition is EngineSettings.HotbarEdge.Left or EngineSettings.HotbarEdge.Right;
        if (!force && _hotbarVertical == vertical)
            return;
        _hotbarVertical = vertical;
        string left = "Settings.Interface.Hotbar.Left".AsLocale("Left").Resolve();
        string right = "Settings.Interface.Hotbar.Right".AsLocale("Right").Resolve();
        string top = "Settings.Interface.Hotbar.Top".AsLocale("Top").Resolve();
        string bottom = "Settings.Interface.Hotbar.Bottom".AsLocale("Bottom").Resolve();
        string center = "Settings.Interface.Hotbar.Center".AsLocale("Center").Resolve();
        _hotbarPositionChoice.Options = new[] { left, right, top, bottom };
        _hotbarAlignmentChoice.Options = vertical ? new[] { top, center, bottom } : new[] { left, center, right };
    }

    // LIVE STATE

    protected override void OnShow()
    {
        base.OnShow();
        // catches a pad plugged in, a rebind made elsewhere, or an avatar spawned while the screen was closed
        BuildDeviceChoices(input: true);
        BuildDeviceChoices(input: false);
        BuildStreamDeviceChoices();
        BuildWebAccessRows();
        if (_activeCategory.StartsWith(CloudPath, StringComparison.Ordinal))
            LoadCloudVariables(force: false);
        RefreshHotbarChoices();
        RefreshGraphicsPreset();
        RefreshBodyTracking(force: true);
        _entryView?.RefreshValues();
        MarkDirty();
    }

    protected override void OnHide()
    {
        CancelPendingRebind();
        base.OnHide();
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (!Slot.ActiveSelf.Value)
            return;

        if (_entryViewport != null && _rowFit.Update(_entryViewport.ArrangedRect.width))
            _entryView?.Refresh();
        _entryScrollbar?.Refresh();
        PumpRebindCapture();

        _refreshAccum += delta;
        if (_refreshAccum < RefreshInterval)
            return;
        _refreshAccum = 0f;

        ApplyTurnModeGating();
        ApplyTooltipGating();
        ApplyHeightStep();
        RefreshHotbarChoices();
        RefreshGraphicsPreset();
        RefreshBodyTracking();
        if (WebAccess.Shared.Version != _webAccessVersion)
            BuildWebAccessRows();
        if (Favourites.Version != _favouritesVersion)
            BuildFavouriteRows();
        if (_activeCategory == NetworkPath)
            RefreshNodeChoice(delta: RefreshInterval);
        CloudTick();
        _entryView?.RefreshValues();
    }

    private void ApplyTurnModeGating()
    {
        var items = _entries.ItemsAt("movement");
        for (int i = 0; i < items.Count; i++)
        {
            if (items[i].Tag is EngineSettings.TurnStyle style)
                items[i].Interactable = EngineSettings.TurnMode == style;
        }
    }

    // delay greys out with tooltips off
    private void ApplyTooltipGating()
    {
        if (_tooltipDelayRow != null)
            _tooltipDelayRow.Interactable = EngineSettings.Tooltips;
    }

    // inch steps in imperial so every notch is a new label, centimetre otherwise
    // set on the tick so units synced from the account change it too
    private void ApplyHeightStep()
    {
        if (_heightRow != null)
            _heightRow.Step = BodyHeight.Step;
    }

    // polls the map's listener, doesn't drive it. capture runs inside the input pass where the raw devices are, this
    // only notices when it's done
    private void PumpRebindCapture()
    {
        if (_activeCategory != "controls")
            return;
        var map = Engine.Current?.InputInterface?.Actions;
        if (map == null)
            return;

        switch (map.CaptureStatus)
        {
            case InputBindingMap.CaptureState.Listening:
                _controlsStatus = CapturePromptText(map.CaptureTarget?.Label ?? string.Empty, map.CapturePrompt);
                break;

            case InputBindingMap.CaptureState.Captured:
                var bound = map.CaptureConflicts;
                if (bound.Count > 0)
                {
                    var names = new List<string>(bound.Count);
                    foreach (var conflict in bound)
                        names.Add(conflict.Label);
                    _controlsStatus = "Settings.Controls.BoundConflicts"
                        .AsLocale("Bound. Also used by: {0}.", string.Join(", ", names));
                }
                else
                {
                    _controlsStatus = "Settings.Controls.Bound".AsLocale("Bound.");
                }
                map.ClearCapture();
                PersistBindings();
                _entryView?.RefreshValues();
                break;

            case InputBindingMap.CaptureState.Cancelled:
                map.ClearCapture();
                _controlsStatus = "Settings.Controls.RebindCancelled".AsLocale("Rebind cancelled.");
                _entryView?.RefreshValues();
                break;
        }
    }

    internal void BeginRebind(InputAction action, InputDeviceKind[] devices, bool addBinding = false)
    {
        var input = Engine.Current?.InputInterface;
        var map = input?.Actions;
        if (map == null)
            return;
        map.ClearCapture();
        if (!input!.IsVRActive && devices.Length == 1
            && devices[0] is InputDeviceKind.VRController or InputDeviceKind.Gamepad)
        {
            OpenControllerBindingPicker(action, devices[0], addBinding);
            return;
        }
        ListenForBinding(action, devices, addBinding);
    }

    private void ListenForBinding(InputAction action, InputDeviceKind[] devices, bool addBinding)
    {
        var map = Engine.Current?.InputInterface?.Actions;
        if (map == null)
            return;
        map.BeginCapture(action, addBinding, devices);
        _controlsStatus = CapturePromptText(action.Label, map.CapturePrompt);
        _entryView?.RefreshValues();
    }

    private void OpenControllerBindingPicker(InputAction action, InputDeviceKind device, bool addBinding)
    {
        var map = Engine.Current?.InputInterface?.Actions;
        var host = ModalHost.For(Slot);
        if (map == null || host == null)
            return;
        var controls = new List<ControlRef>();
        if (device == InputDeviceKind.VRController)
        {
            foreach (var side in new[] { Chirality.Left, Chirality.Right })
                foreach (var id in InputControlCatalog.ControlsFor(device))
                    controls.Add(ControlRef.VR(side, id));
        }
        else
        {
            foreach (var id in InputControlCatalog.ControlsFor(device))
                controls.Add(ControlRef.Pad(id));
        }

        var request = new ModalRequest
        {
            Title = "Settings.Controls.PickBinding".AsLocale("Bind {0}", action.Label),
            Message = "Settings.Controls.PickBindingHint".AsLocale("Choose a controller input. The controller does not need to be connected."),
            SearchChoices = true,
            CloseOnChoice = true,
            Invoker = Slot,
            ChoiceChanged = index =>
            {
                if (index < 0 || index >= controls.Count || IsDestroyed)
                    return;
                if (map.BindControllerControl(action, controls[index], addBinding))
                    PumpRebindCapture();
            },
        };
        for (int i = 0; i < controls.Count; i++)
        {
            request.AddChoice(controls[i].Describe());
            foreach (var binding in action.Bindings)
                if (binding.Control == controls[i] && request.SelectedChoice < 0)
                    request.SelectedChoice = i;
        }
        request.AddOption("Modal.Cancel".AsLocale("Cancel"));
        if (map.IsDeviceAvailable(device))
        {
            request.AddOption("Settings.Controls.Listen".AsLocale("Listen for input"));
            request.Completed = result =>
            {
                if (result.Index == 1 && !IsDestroyed)
                    ListenForBinding(action, new[] { device }, addBinding);
            };
        }
        host.Open(request);
    }

    // pads have no Escape, the listener times out by itself when nothing comes
    private static LocaleText CapturePromptText(string label, string prompt)
        => InputHints.PadNames
            ? "Settings.Controls.CapturePromptPad".AsLocale("For \"{0}\": {1}. Leave it a few seconds to cancel.", label, prompt)
            : "Settings.Controls.CapturePrompt".AsLocale("For \"{0}\": {1}. Escape cancels.", label, prompt);

    internal void ClearAllBindings(InputAction action)
    {
        var map = Engine.Current?.InputInterface?.Actions;
        if (map == null)
            return;
        map.ClearBindings(action, InputDeviceKind.Keyboard, InputDeviceKind.Mouse, InputDeviceKind.Gamepad, InputDeviceKind.VRController);
        PersistBindings();
        _controlsStatus = "Settings.Controls.Cleared".AsLocale("Cleared every binding for \"{0}\".", action.Label);
        _entryView?.RefreshValues();
    }

    internal void ResetBinding(InputAction action)
    {
        var map = Engine.Current?.InputInterface?.Actions;
        if (map == null)
            return;
        map.ResetToDefaults(action);
        PersistBindings();
        _controlsStatus = "Settings.Controls.Restored".AsLocale("Restored the stock binding for \"{0}\".", action.Label);
        _entryView?.RefreshValues();
    }

    private void ResetAllBindings()
    {
        var map = Engine.Current?.InputInterface?.Actions;
        if (map == null)
            return;
        map.ResetAllToDefaults();
        PersistBindings();
        _controlsStatus = "Settings.Controls.AllReset".AsLocale("Every control is back to stock.");
        _entryView?.RefreshValues();
    }

    private static void PersistBindings() => Engine.Current?.InputInterface?.SaveBindingOverrides();

    private void CancelPendingRebind()
    {
        var map = Engine.Current?.InputInterface?.Actions;
        if (map == null || map.CaptureStatus != InputBindingMap.CaptureState.Listening)
            return;
        map.ClearCapture();
        _controlsStatus = "Settings.Controls.RebindCancelled".AsLocale("Rebind cancelled.");
    }

    private static string DescribePad()
    {
        var input = Engine.Current?.InputInterface;
        var pad = input?.Gamepad;
        if (pad == null || !pad.IsConnected)
            return "Settings.Controls.Gamepad.None".AsLocale("none connected").Resolve();
        int count = input?.GetGamepadDriver()?.ConnectedPadCount ?? 1;
        return count > 1 ? "Settings.Controls.Gamepad.Idle".AsLocale("{0} (+{1} idle)", pad.DeviceName, count - 1).Resolve() : pad.DeviceName;
    }

    private static string DescribeLastInput()
    {
        var map = Engine.Current?.InputInterface?.Actions;
        return map?.LastActivatedBinding?.Describe() ?? "-";
    }

    internal LocomotionController? GetLocalLocomotionController()
    {
        var userRoot = World?.LocalUser?.Root;
        if (userRoot == null)
            return null;
        return userRoot.GetRegisteredComponent<LocomotionController>() ?? userRoot.Slot?.GetComponent<LocomotionController>();
    }

    internal void SelectLocomotionModule(LocomotionModule module)
    {
        var locomotion = GetLocalLocomotionController();
        if (locomotion == null || !locomotion.IsModuleUsable(module))
            return;
        locomotion.ActivateModule(module);
        // picking here sets the preference for future spawns, the radial menu only changes the live module
        EngineSettings.PreferredLocomotion = module.DisplayName;
    }

    private void MarkDirty() => Slot.GetComponentInParents<Canvas>()?.MarkDirty();
}
