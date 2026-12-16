// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Layout;
using Helio.UI.Listing;
using Lumora.Core.Files;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// laid by hand so a narrow window stacks the tools and puts the places away
public sealed partial class FileBrowserScreen
{
    private const float SideWidth = 214f;
    private const float SideLeast = 700f;
    private const float Margin = 22f;
    private const float TopMargin = 14f;
    private const float ToolHeight = 32f;
    private const float ToolGap = 8f;
    private const float PathLeast = 220f;
    private const float SearchWidth = 200f;
    private const float FootHeight = 52f;
    private const float FootRight = 38f;
    private const float AccessHeight = 48f;

    private static readonly color Hue = ActionColour.Of(ActionColour.Files);

    private Slot? _side;
    private Slot? _sideRule;
    private Slot? _main;
    private Slot? _nav;
    private Slot? _tools;
    private Slot? _foot;
    private RectTransform? _gridRect;
    private RectTransform? _statusRect;
    private QuickButton? _drivesButton;
    private QuickButton? _newFolderButton;
    private QuickButton? _openFolderButton;
    private QuickButton? _rawButton;
    private QuickButton? _saveHereButton;
    private Slot? _searchClear;
    private float2 _laid;
    private bool _laidAccess;
    private bool _laidSave;
    private bool _hinted = true;
    private float _gridHeight;
    private float _contentHeight;

    protected internal override bool ToEdges => true;

    private void BuildLook(Dashboard dash, Slot root)
    {
        _side = SettingsUI.Child(root, "Places", float2.Zero, new float2(0f, 1f), float2.Zero, new float2(SideWidth, 0f));
        BuildRail(_side);
        _sideRule = SettingsUI.Child(root, "PlacesRule", float2.Zero, new float2(0f, 1f), new float2(SideWidth, 0f), new float2(SideWidth + 1f, 0f));
        _sideRule.AttachComponent<Image>().Tint.Value = BigPaint.Rule;

        _main = SettingsUI.Fill(root, "Main", SideWidth + 1f);
        BuildTools(dash, _main);
        BuildAccessStrip(dash, _main);
        BuildGrid(dash, _main);
        BuildFoot(dash, _main);
        BuildNewFolderModal(dash, root);
    }

    private void BuildTools(Dashboard dash, Slot main)
    {
        _nav = Strip(main, "Nav");
        var up = QuickButton.InRow(dash, _nav, "Up", "up", LocaleText.Empty, QuickButton.Look.Plain, GoUp);
        LocaleTextRegistry.Bind(up.Button.Tip, UpLabel);
        _drivesButton = QuickButton.InRow(dash, _nav, "Drives", "drive", DrivesLabel, QuickButton.Look.Plain, ShowComputer);
        _drivesButton.SetShown(false);

        var path = Cell(_nav, "Path", PathLeast * 0.6f);
        _pathInput = DashTextField.Attach(path, _font, DashTheme.FontSmall, PathHint.Resolve(), 1024, BigPaint.CardRim);
        LocaleTextRegistry.Bind(_pathInput.Placeholder, PathHint);
        _pathPanel = path.GetComponent<RoundedPanel>();
        _pathInput.EditingStarted += _ =>
        {
            _pathSubmitted = false;
            SetSearchFocus(false);
            _pathInput?.SelectRange(0, _pathInput.Text.Value?.Length ?? 0);
        };
        _pathInput.EditingFinished += (_, typed) => SubmitPath(typed);
        // FocusLost fires first on Enter too, cheers, so restore waits a frame to see if a submit followed
        _pathInput.FocusLost += (_, _) => RunInUpdates(1, RestorePathIfAbandoned);

        // typing anywhere on this screen already searches, pressing the field is only for the VR keyboard
        _tools = Strip(main, "Tools");
        var well = Cell(_tools, "Search", 88f);
        _searchWell = SettingsUI.Panel(well, DashTheme.Field, BigPaint.CardRim, DashTheme.RadiusControl);
        well.AttachComponent<Button>().Clicked += (_, _) => SetSearchFocus(!_searchFocused);
        var left = new float2(0f, 0.5f);
        var glass = SettingsUI.Child(well, "Glass", left, left, new float2(11f, -7f), new float2(25f, 7f)).AttachComponent<Image>();
        glass.Texture.Target = dash.IconProvider("inspect");
        glass.PreserveAspect.Value = true;
        glass.HitTarget.Value = false;
        glass.Tint.Value = DashTheme.TextMuted;
        _searchLabel = SettingsUI.Label(well, "Text", _font, DashTheme.FontSmall, DashTheme.TextMuted, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(32f, 0f), new float2(-8f, 0f));
        _searchLabel.HitTarget.Value = false;
        _searchLabel.Content.Value = SearchHint.Resolve();
        var right = new float2(1f, 0.5f);
        _searchClear = SettingsUI.Child(well, "Clear", right, right, new float2(-28f, -12f), new float2(-4f, 12f));
        BigTitleRow.IconButton(dash, _searchClear, "close", 11f, QuickWorldLocale.ClearSearch, () => SetSearch(string.Empty), plated: false);
        _searchClear.ActiveSelf.Value = false;

        var refresh = QuickButton.InRow(dash, _tools, "Refresh", "refresh", LocaleText.Empty, QuickButton.Look.Plain, Refresh);
        LocaleTextRegistry.Bind(refresh.Button.Tip, RefreshLabel);
        _newFolderButton = QuickButton.InRow(dash, _tools, "NewFolder", "plus", NewFolderLabel, QuickButton.Look.Plain, OpenNewFolderDialog);
        _openFolderButton = QuickButton.InRow(dash, _tools, "OpenFolder", "files", OpenFolderLabel, QuickButton.Look.Plain, OpenFolderHere);
        LocaleTextRegistry.Bind(_openFolderButton.Button.Tip, OpenFolderTip);
    }

    private static Slot Strip(Slot parent, string name)
    {
        var strip = SettingsUI.Child(parent, name, new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero);
        var row = strip.AttachComponent<HorizontalLayout>();
        row.Spacing.Value = ToolGap;
        row.StretchWidth.Value = false;
        row.StretchHeight.Value = true;
        return strip;
    }

    // takes what the buttons leave, so none of them loses its word for it
    private static Slot Cell(Slot strip, string name, float least)
    {
        var slot = strip.AddSlot(name);
        slot.AttachComponent<RectTransform>();
        slot.AttachComponent<DrawBatchRoot>();
        var size = slot.AttachComponent<LayoutElement>();
        size.MinWidth.Value = least;
        size.PreferredWidth.Value = least;
        size.FlexibleWidth.Value = 1f;
        size.MinHeight.Value = ToolHeight;
        size.PreferredHeight.Value = ToolHeight;
        return slot;
    }

    // width estimate for before the text is measured
    private static float WordWidth(QuickButton? button) => button == null ? 0f : 46f + BigAction.Letters(button.Word);

    // a strip over the grid when the phone said no to file access, with the two ways to change it - xlinka

    private void BuildAccessStrip(Dashboard dash, Slot main)
    {
        _accessStrip = SettingsUI.Child(main, "Access", new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero);
        _accessStrip.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(_accessStrip, BigPaint.Card, BigPaint.SoftRim(DashTheme.Warning), DashTheme.RadiusCard);
        var row = QuickCentre.Row(_accessStrip, "Ways", ToolGap, MainAxisAlignment.End, 12f, 8f);
        var allow = QuickButton.InRow(dash, row, "Allow", "check", AccessAllow, QuickButton.Look.Soft, () => StorageAccess.Current?.Ask(), hue: Hue);
        var settings = QuickButton.InRow(dash, row, "Settings", "settings", AccessSettings, QuickButton.Look.Plain, () => StorageAccess.Current?.OpenSettings());
        _accessText = SettingsUI.Label(_accessStrip, "Text", _font, DashTheme.FontLabel, DashTheme.Text, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(14f, 2f), new float2(-(WordWidth(allow) + WordWidth(settings) + 24f), -2f));
        _accessText.WordWrap.Value = true;
        _accessText.HitTarget.Value = false;
        _accessStrip.ActiveSelf.Value = false;
    }

    private void BuildGrid(Dashboard dash, Slot main)
    {
        var area = SettingsUI.Fill(main, "Grid");
        _gridRect = SettingsUI.Rect(area);
        var viewport = SettingsUI.Fill(area, "Viewport");
        _viewportRect = SettingsUI.Rect(viewport);
        viewport.AttachComponent<Mask>().ShowShape.Value = false;
        _scroll = viewport.AttachComponent<ScrollRect>();
        _scroll.ScrollSensitivity.Value = new float2(1f, 1f);
        // a second press opens or imports, act on release so a drag can't trigger either
        _scroll.RowsActOnRelease.Value = true;
        _scroll.ScrollChanged += (_, _) => RelayoutVirtual(force: false);

        // no GridLayout on purpose, cards are virtualized, placed by index, RelayoutVirtual
        // an auto-layout walking every child every frame defeats the bloody point -xlinka
        _contentSlot = SettingsUI.Child(viewport, "Content", new float2(0f, 1f), float2.One, new float2(0f, -CardHeight), float2.Zero);
        _contentRect = SettingsUI.Rect(_contentSlot);
        _scroll.Content.Target = _contentRect;

        // the hover highlight has its own batch, tinting the card itself would redraw the whole grid
        _hover = SettingsUI.Child(_contentSlot, "Hover", new float2(0f, 1f), new float2(0f, 1f), float2.Zero, float2.Zero);
        _hover.AttachComponent<DrawBatchRoot>();
        SettingsUI.Panel(_hover, color.White.WithAlpha(0.035f), color.Transparent, DashTheme.RadiusCard);
        _hover.ActiveSelf.Value = false;

        var middle = new float2(0.5f, 0.5f);
        _waitSlot = SettingsUI.Child(area, "Wait", middle, middle, new float2(-210f, -26f), new float2(210f, 26f));
        _waitSlot.AttachComponent<DrawBatchRoot>().OverlayLevel = 1;
        SettingsUI.Panel(_waitSlot, DashTheme.Surface, BigPaint.CardRim, DashTheme.RadiusCard);
        _waitLabel = SettingsUI.Label(_waitSlot, "Text", _font, DashTheme.FontBody, DashTheme.Text, TextHorizontalAlignment.Center,
            float2.Zero, float2.One, new float2(12f, 0f), new float2(-12f, 0f)).Shrinks();
        _waitSlot.ActiveSelf.Value = false;

        _bar = BigPane.SlimBar(area);
        _bar.Bind(_scroll, _viewportRect, _contentRect);
    }

    private void BuildFoot(Dashboard dash, Slot main)
    {
        _foot = SettingsUI.Child(main, "Foot", float2.Zero, new float2(1f, 0f), float2.Zero, new float2(0f, FootHeight));
        _foot.AttachComponent<DrawBatchRoot>();
        var rule = SettingsUI.Child(_foot, "Rule", new float2(0f, 1f), float2.One, new float2(0f, -1f), new float2(-1f, 0f)).AttachComponent<Image>();
        rule.Tint.Value = BigPaint.Rule;
        rule.HitTarget.Value = false;
        var row = QuickCentre.Row(_foot, "Tools", ToolGap, MainAxisAlignment.End, 0f, FootRight);
        _saveHereButton = QuickButton.InRow(dash, row, "SaveHere", "save", SaveHereLabel, QuickButton.Look.Accent, SaveHeldHere);
        _saveHereButton.SetShown(false);
        _rawButton = QuickButton.InRow(dash, row, "Raw", "document", RawLabel, QuickButton.Look.Plain, ImportSelectedRaw);
        LocaleTextRegistry.Bind(_rawButton.Button.Tip, RawTip);
        _statusLabel = SettingsUI.Label(_foot, "Status", _font, DashTheme.FontSmall, DashTheme.TextDim, TextHorizontalAlignment.Left,
            float2.Zero, float2.One, new float2(Margin, 4f), new float2(-200f, -5f));
        _statusLabel.WordWrap.Value = true;
        _statusLabel.HitTarget.Value = false;
        _statusLabel.Content.Value = PressHint.Resolve();
        _statusRect = SettingsUI.Rect(_statusLabel.Slot);
    }

    private void Lay()
    {
        var room = RectTransform?.ArrangedRect.Size ?? float2.Zero;
        if (room.x <= 1f || room.y <= 1f || _main == null || _nav == null || _tools == null)
            return;
        bool access = _accessStrip is { IsDestroyed: false } strip && strip.ActiveSelf.Value;
        bool save = _saveHereButton is { } held && held.Slot.ActiveSelf.Value;
        if (room == _laid && access == _laidAccess && save == _laidSave)
            return;
        _laid = room;
        _laidAccess = access;
        _laidSave = save;

        bool side = room.x >= SideLeast;
        ListingStyle.SetActive(_side!, side);
        ListingStyle.SetActive(_sideRule!, side);
        _drivesButton!.SetShown(!side);
        float left = side ? SideWidth + 1f : 0f;
        SettingsUI.SetOffsets(SettingsUI.Rect(_main), new float2(left, 0f), float2.Zero);
        float width = room.x - left - Margin * 2f;

        float tools = SearchWidth + ToolHeight + WordWidth(_newFolderButton) + WordWidth(_openFolderButton) + ToolGap * 3f;
        float path = ToolHeight + ToolGap + PathLeast + (side ? 0f : WordWidth(_drivesButton) + ToolGap);
        bool single = width >= path + ToolGap + tools;
        SettingsUI.Place(_nav, Margin, TopMargin, single ? width - tools - ToolGap : width, ToolHeight);
        SettingsUI.Place(_tools, single ? Margin + width - tools : Margin, single ? TopMargin : TopMargin + ToolHeight + ToolGap, single ? tools : width, ToolHeight);
        // too narrow for the hint, only the search icon shows
        _hinted = (single ? SearchWidth : width - tools + SearchWidth) - 40f >= BigAction.Letters(SearchHint.Resolve());
        if (_search.Length == 0 && _searchLabel != null)
            ListingStyle.SetText(_searchLabel, _hinted ? SearchHint.Resolve() : string.Empty);
        float top = TopMargin + (single ? ToolHeight : ToolHeight * 2f + ToolGap) + 12f;
        if (access)
        {
            SettingsUI.Place(_accessStrip!, Margin, top, width, AccessHeight);
            top += AccessHeight + 10f;
        }
        float right = FootRight + WordWidth(_rawButton) + (save ? WordWidth(_saveHereButton) + ToolGap : 0f) + 12f;
        // too little room beside the buttons, the text goes to three lines
        bool tight = room.x - left - Margin - right < 340f;
        float foot = tight ? FootHeight + 10f : FootHeight;
        float size = tight ? DashTheme.FontLabel : DashTheme.FontSmall;
        if (_statusLabel != null && _statusLabel.Size.Value != size)
            _statusLabel.Size.Value = size;
        SettingsUI.SetOffsets(SettingsUI.Rect(_foot!), float2.Zero, new float2(0f, foot));
        SettingsUI.SetOffsets(_gridRect!, new float2(Margin, foot), new float2(-Margin, -top));
        SettingsUI.SetOffsets(_statusRect!, new float2(Margin, 4f), new float2(-right, -5f));
        _gridHeight = room.y - top - foot;
        _bar?.RefreshAt(_gridHeight, _contentHeight);
    }
}
