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
    private const string KindLocomotion = "locomotion";
    private const string KindNavCategory = "nav";
    private const string KindWebAccess = "webaccess";
    private const string KindEyePreview = "eyepreview";
    private const string KindVideoMemory = "videomemory";
    private const string KindHeight = "height";
    private const string KindFontPath = "fontpath";
    private const string KindVolume = "volume";
    private const string AudioPath = "audio";
    private const string GeneralPath = "general";
    private const string DevicesPath = "devices";

    private const float RefreshInterval = 0.1f;

    private Dashboard? _dashboard;
    private readonly SettingsFonts _fonts = new();
    private ListingStyle _style = new ListingStyle();
    private readonly ListingItemSource _categories = new();
    private readonly ListingItemSource _entries = new();
    private ListingView? _sidebarView;
    private ListingView? _entryView;
    private RectTransform? _entryViewport;
    private DashScrollbar? _entryScrollbar;
    private readonly SettingsRowFit _rowFit = new();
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
            RowSpacing = SettingsMetrics.SectionGap,
        };

        BuildCategories();
        BuildEntries();
        _rowFit.IndentOf = _pageSource!.IndentOf;
        _pageSource.Found = FoundRows;
        BuildFrame(builder.Current);

        LocaleManager.Changed += OnLocaleChanged;
        _localeHooked = true;

        string wanted = _wantedPage ?? string.Empty;
        _wantedPage = null;
        if (!Folded)
            OpenPage(GeneralPath);
        if (wanted.Length > 0)
            OpenPage(wanted);
    }

    public override void OnDestroy()
    {
        if (_localeHooked)
        {
            LocaleManager.Changed -= OnLocaleChanged;
            _localeHooked = false;
        }
        _fold?.Detach();
        _pageSource?.Detach();
        ForgetHostSecrets();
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
        ServersLocaleChanged();
        _sidebarView?.RefreshValues();
        // row heights were measured with the old language's words
        _rowFit.MarkStale();
        _entryView?.RefreshValues();
        ShowRail();
        ShowHead();
        MarkDirty();
    }

    private ListingTemplateMapper BuildEntryTemplates()
    {
        var labels = new SettingsLabelTemplate(_fonts) { Fit = _rowFit };
        var mapper = new ListingTemplateMapper { DefaultHeight = SettingsMetrics.RowHeight };
        mapper.Map<ListingHeader>(new SettingsSectionTemplate(_fonts));
        mapper.Map<ListingToggle>(new SettingsToggleTemplate(_fonts) { Fit = _rowFit });
        mapper.Map<ListingSlider>(new SettingsSliderTemplate(_fonts) { Fit = _rowFit });
        mapper.MapKind(KindVolume, new SettingsSliderTemplate(_fonts) { Fit = _rowFit, Mutes = true, Icons = Icon });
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
        mapper.Map<SettingsOpener>(new SettingsOpenerTemplate(_fonts, ToggleOpener, Icon) { Fit = _rowFit });
        mapper.Map<SettingsPerson>(new SettingsPersonTemplate(_fonts, _dashboard) { Fit = _rowFit });
        mapper.MapKind(SettingsPageSource.KindCards, new SettingsPageCardsTemplate(_fonts, _rowFit, OpenPage, Icon));
        mapper.MapKind(SettingsPageSource.KindSwitches, new SettingsSwitchesTemplate(_fonts) { Fit = _rowFit });
        mapper.MapKind(SettingsPageSource.KindFields, new SettingsFieldsTemplate(_fonts) { Fit = _rowFit });
        mapper.MapKind(KindFound, new SettingsFoundTemplate(_fonts, GoToFound, Icon) { Fit = _rowFit });
        mapper.MapKind(KindBindSearch, new BindSearchTemplate(_fonts, this, Icon) { Fit = _rowFit });
        mapper.MapKind(KindBindSection, new BindSectionTemplate(_fonts, this, Icon) { Fit = _rowFit });
        mapper.MapKind(KindBindRow, new BindRowTemplate(_fonts, this, Icon) { Fit = _rowFit });
        mapper.MapKind(KindLocomotion, new SettingsLocomotionTemplate(_fonts, this) { Fit = _rowFit });
        mapper.MapKind(KindWebAccess, new WebAccessRowTemplate(_fonts, this) { Fit = _rowFit });
        MapDeviceRows(mapper);
        mapper.MapKind(KindVideoMemory, new VideoMemoryRowTemplate(_fonts) { Fit = _rowFit });
        mapper.MapKind(KindProse, new SettingsProseTemplate(_fonts) { Fit = _rowFit });
        mapper.MapKind(KindVehicleDevice, new VehicleDeviceRowTemplate(_fonts, this) { Fit = _rowFit });
        mapper.MapKind(KindVehicleControl, new VehicleControlRowTemplate(_fonts, this) { Fit = _rowFit });
        return mapper;
    }

    private void BuildCategories()
    {
        _pages.Clear();
        _pageOrder.Clear();
        AddCategory(GeneralPath, "settings", "Settings.Category.General".AsLocale("General"));
        AddCategory(AccessibilityPath, "accessibility", "Settings.Category.Accessibility".AsLocale("Accessibility"));
        AddCategory(DevicesPath, "vr-controller", "Settings.Category.Devices".AsLocale("Devices"));
        AddCategory(AudioPath, "volume", "Settings.Category.Audio".AsLocale("Audio"));
        AddCategory("graphics", "image", "Settings.Category.Graphics".AsLocale("Graphics"));
        AddCategory("movement", "walk", "Settings.Category.Movement".AsLocale("Movement"));
        AddCategory(ControlsPath, "gamepad", ControlsTitle);
        AddCategory("interface", "workspace", "Settings.Category.Interface".AsLocale("Interface"));
        AddCategory(CloudPath, "package", "Settings.Category.CloudVariables".AsLocale("Cloud Variables"));
        AddCategory(ServersPath, "drive-network", "Settings.Category.Servers".AsLocale("Servers"));
        AddCategory(NetworkPath, "broadcast", "Settings.Category.Network".AsLocale("Network"));
        AddCategory(BackupPath, "save", "Settings.Category.Backup".AsLocale("Backup"));
    }

    // ENTRIES

    private void BuildEntries()
    {
        _entries.ClearAll();
        BuildGeneral();
        BuildAccessibility();
        BuildDevices();
        BuildAudio();
        BuildGraphics();
        BuildMovement();
        BuildControls();
        BuildInterface();
        BuildCloudVariables();
        BuildServers();
        BuildNetwork();
        BuildBackup();
        FinishPages();
    }

    private static bool HasDesktopWindow => !Engine.IsMobilePlatform;
    private static bool DrawsOwnScreen => !Engine.IsStandaloneHeadset;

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
    {
        var slider = Slider(path, key, label, range.Min, range.Max, range.Step, read, write, format);
        if (range.Top > range.Max)
            slider.TypedMax = range.Top;
        return slider;
    }

    // a level with its own mute beside it, the level stays where it is while muted - xlinka
    private ListingSlider Volume(string path, string key, LocaleText label, in SettingRange range,
        Func<float> read, Action<float> write, Func<bool> muted, Action<bool> mute)
    {
        var slider = Slider(path, key, label, range, read, write, v => $"{v * 100f:0}%");
        slider.Kind = KindVolume;
        slider.Tag = new SliderMute(muted, mute);
        return slider;
    }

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
        if (_activeCategory == ServersPath)
            LoadHostKeys(force: false);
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

        FitFrame();
        _entryScrollbar?.Refresh();
        _railScrollbar?.Refresh();
        FadeFound(delta);
        PumpRebindCapture();
        TickVehicles(delta);

        _refreshAccum += delta;
        if (_refreshAccum < RefreshInterval)
            return;
        _refreshAccum = 0f;

        ApplyTurnModeGating();
        ApplyTooltipGating();
        ApplyHeightStep();
        FollowStandRows();
        RefreshHotbarChoices();
        RefreshGraphicsPreset();
        RefreshDevices(RefreshInterval);
        if (SheetAt(_activeCategory) is { } sheet)
            ReadSheet(sheet);
        if (WebAccess.Shared.Version != _webAccessVersion)
            BuildWebAccessRows();
        if (Favourites.Version != _favouritesVersion)
            BuildFavouriteRows();
        FollowAudioDevices();
        if (_activeCategory == NetworkPath)
            RefreshNodeChoice(delta: RefreshInterval);
        CloudTick();
        ServersTick();
        CacheTick();
        FollowPages();
        _entryView?.RefreshValues();
    }

    private void ApplyTurnModeGating()
    {
        ApplyTurnModeGating(MovementPath);
        ApplyTurnModeGating(AccessibilityComfortPath);
    }

    private void ApplyTurnModeGating(string path)
    {
        var items = _entries.ItemsAt(path);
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

    // the dash has its own user with no body, the one that walks is in the focused world - xlinka
    internal LocomotionController? GetLocalLocomotionController()
    {
        var userRoot = Engine.Current?.WorldManager?.FocusedWorld?.LocalUser?.Root;
        if (userRoot == null)
            return null;
        return userRoot.GetRegisteredComponent<LocomotionController>() ?? userRoot.Slot?.GetComponent<LocomotionController>();
    }

    internal void SelectLocomotionModule(LocomotionModule module)
    {
        var locomotion = GetLocalLocomotionController();
        if (locomotion == null || !locomotion.IsModuleUsable(module))
            return;
        locomotion.World?.RunSynchronously(() =>
        {
            if (!locomotion.IsDestroyed && !module.IsDestroyed)
                locomotion.ActivateModule(module);
        });
        // picking here sets the preference for future spawns, the radial menu only changes the live module
        EngineSettings.PreferredLocomotion = module.DisplayName;
    }

    private void MarkDirty() => Slot.GetComponentInParents<Canvas>()?.MarkDirty();
}
