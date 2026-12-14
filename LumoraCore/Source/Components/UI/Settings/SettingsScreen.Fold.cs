// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;

namespace Lumora.Core.Components.UI;

// the quick menu's settings. no rail and no title, one list with the everyday rows on top and every category folded
// under them. the rows and their templates are this screen's own, so nothing is lost or behaves differently - xlinka
public sealed partial class SettingsScreen
{
    private static readonly LocaleText EverydayLabel = "Settings.Fold.Everyday".AsLocale("Everyday");
    private static readonly LocaleText AllLabel = "Settings.Fold.All".AsLocale("Everything else");

    private static readonly (string Path, string Key)[] Everyday =
    {
        (AudioPath, "volume"),
        (AudioPath, "voicevolume"),
        (AudioPath, "micmode"),
        (AudioPath, "inputdevice"),
        ("graphics", "preset"),
        ("movement", "locomotion"),
        ("movement", "turnmode"),
        ("movement", "snapangle"),
        ("movement", "smoothspeed"),
        ("interface", "nameplates"),
        (GeneralPath, "height"),
        (GeneralPath, "seatedmode"),
        ("interface", "uisize"),
        ("interface", ModeKey),
    };

    private const string ModeKey = "uimode";

    private SettingsFoldSource? _fold;

    // set before the screen first shows
    public bool Folded { get; set; }

    internal SettingsFoldSource? Fold => _fold;
    internal ListingView? EntryView => _entryView;

    private void BuildFolded(Slot root)
    {
        BuildCategories();
        BuildEntries();
        // out of their sections two rows' own words say too little, Mode and Voice, so they get fuller names here
        foreach (var item in _entries.ItemsAt("movement"))
        {
            if (item.Key == "locomotion")
                item.LabelText = "Settings.Category.Movement".AsLocale("Movement");
        }
        foreach (var item in _entries.ItemsAt(AudioPath))
        {
            if (item.Key == "voicevolume")
                item.LabelText = "Settings.Fold.VoiceVolume".AsLocale("Voice Volume");
        }
        var host = SettingsUI.Fill(root, "Entries");
        var viewport = SettingsUI.Fill(host, "Viewport", 0f, 0f, DashScrollbar.Width + DashTheme.Gap, 0f);
        _entryViewport = SettingsUI.Rect(viewport);
        _fold = new SettingsFoldSource(_entries, _categories.ItemsAt(string.Empty), Everyday, EverydayLabel, AllLabel);
        var templates = BuildEntryTemplates();
        templates.MapKind(SettingsFoldSource.KindFold, new SettingsFoldTemplate(_fonts, category => _fold?.IsOpen(category) == true,
            ToggleFold, icon => _dashboard?.IconProvider(icon)));
        _entryView = ListingView.Attach(viewport, _style, templates, _fold);
        if (_entryView.Scroll != null)
            _entryView.Scroll.RowsActOnRelease.Value = true;
        _entryScrollbar = DashScrollbar.OnRightEdge(host, 0f, 0f, 0f);
        _entryScrollbar.Bind(_entryView.Scroll, _entryViewport,
            _entryView.ContentSlot == null ? null : SettingsUI.Rect(_entryView.ContentSlot), MarkDirty);
        _entryView.SetPath(SettingsFoldSource.Path);
        LocaleManager.Changed += OnLocaleChanged;
        _localeHooked = true;
    }

    // one category open at a time, so the code that watches the open category, rebinding and node checks, sees it
    internal void ToggleFold(string category)
    {
        if (_fold == null)
            return;
        CancelPendingRebind();
        string? open = _fold.IsOpen(category) ? null : category;
        _activeCategory = open ?? string.Empty;
        _fold.Open = open;
        if (open == NetworkPath)
            MeasureNodes(force: false);
        if (open == CloudPath)
            LoadCloudVariables(force: false);
        _entryView?.RefreshValues();
        MarkDirty();
    }

    // the menu row, Simple first since that is the one people pick it for
    private ListingChoice ModeChoice() => new(ModeKey, "Settings.Interface.Mode".AsLocale("Menu"))
    {
        Options = new[]
        {
            "Settings.Interface.Mode.Simple".AsLocale("Simple").Resolve(),
            "Settings.Interface.Mode.Advanced".AsLocale("Advanced").Resolve(),
        },
        Read = () => EngineSettings.UiMode == EngineSettings.InterfaceMode.Simple ? 0 : 1,
        Write = index => EngineSettings.UiMode = index == 0 ? EngineSettings.InterfaceMode.Simple : EngineSettings.InterfaceMode.Advanced,
        DetailText = "Settings.Interface.Mode.Hint".AsLocale("Simple is one small menu for getting around. Advanced is the full dashboard with every tool"),
    };
}
