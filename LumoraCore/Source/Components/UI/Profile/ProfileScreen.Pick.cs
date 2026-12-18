// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

// CHOOSING A PICTURE
// the inventory opens in the middle of the page, the preview keeps showing what the draft holds -xlinka
public sealed partial class ProfileScreen
{
    private Slot? _pickHost;
    private Text? _pickTitle;
    private Text? _pickPath;
    private ListingView? _pickView;
    private readonly ListingItemSource _pickRows = new();
    private PeoplePictureCache? _pickPictures;
    private InventoryPicker? _picker;
    private bool _picking;
    private bool _pickBanner;
    private bool _pickDirty;
    private float _pickWidth;

    internal bool Picking => _picking;
    internal ListingView? PickList => _pickView;

    private void BuildPicker(Slot middle)
    {
        var dash = _dashboard!;
        _pickHost = SettingsUI.Fill(middle, "Picker", Side, FootTall + 4f, Side, HeadTop);
        var back = SettingsUI.Child(_pickHost, "Back", new float2(0f, 1f), new float2(0f, 1f), new float2(0f, -36f), new float2(BigAction.WidthFor(PeopleLocale.Back.Resolve()) + 10f, 0f));
        new BigAction(dash, back, "back", PeopleLocale.Back, DashTheme.TextDim, BigAction.Look.Plain, DropPicker);
        _pickTitle = SettingsUI.Label(_pickHost, "Title", BoldFont, DashTheme.FontHeading, DashTheme.Text, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(0f, -66f), new float2(0f, -44f), shrinkToFit: true);
        _pickPath = SettingsUI.Label(_pickHost, "Path", BodyFont, DashTheme.FontSmall, DashTheme.TextMuted, TextHorizontalAlignment.Left,
            new float2(0f, 1f), new float2(1f, 1f), new float2(0f, -86f), new float2(0f, -68f), shrinkToFit: true);
        var viewport = SettingsUI.Fill(_pickHost, "Tiles", 0f, 0f, 0f, 94f);
        var pictures = _pickHost.AddSlot("Pictures");
        pictures.ActiveSelf.Value = false;
        _pickPictures = new PeoplePictureCache(pictures);
        var mapper = new ListingTemplateMapper { DefaultHeight = PeopleMetrics.TileHeight };
        mapper.MapKind(PeopleScreen.KindTiles, new PeopleTileRowTemplate(_fontSet, TilePress, _pickPictures,
            dash.IconProvider("files"), dash.IconProvider("back"), dash.IconProvider));
        _pickView = ListingView.Attach(viewport, new ListingStyle { Font = _fontSet.Body, RowSpacing = 8f, RowFill = color.Transparent, RowBorder = color.Transparent }, mapper, _pickRows);
        if (_pickView.Scroll != null)
            _pickView.Scroll.RowsActOnRelease.Value = true;
        _picker = new InventoryPicker(() => new CloudInventorySource(), () => World, () => _picking, () => _pickDirty = true);
        _pickHost.ActiveSelf.Value = false;
    }

    private void TilePress(Button button, ListingRow row, int index) => button.Clicked += (_, _) =>
    {
        if (row.Item is PeopleTileRowItem tiles && index < tiles.Tiles.Count)
            PickTile(tiles.Tiles[index]);
    };

    private void OpenPicker(bool banner)
    {
        if (_picker == null || _pickHost == null)
            return;
        FlushTyping();
        _picking = true;
        _pickBanner = banner;
        LocaleTextRegistry.Bind(_pickTitle!, banner ? PeopleLocale.PickBannerTitle : PeopleLocale.PickPictureTitle);
        ListingStyle.SetActive(_pickHost, true);
        _picker.Open(items: false);
        _pickDirty = true;
        _paint = true;
    }

    private void DropPicker()
    {
        if (!_picking)
            return;
        _picking = false;
        if (_pickHost != null)
            ListingStyle.SetActive(_pickHost, false);
        _pickRows.ClearAll();
        _paint = true;
    }

    private void StepPicker()
    {
        if (!_picking || _picker == null || _pickView == null)
            return;
        if (_pickPictures != null && _pickPictures.Settle())
            _pickView.RefreshValues();
        float width = SettingsUI.Rect(_pickView.Slot).ArrangedRect.width;
        if (width > 40f && MathF.Abs(width - _pickWidth) > 0.5f)
        {
            _pickWidth = width;
            _pickDirty = true;
        }
        if (!_pickDirty)
            return;
        _pickDirty = false;
        ListingStyle.SetText(_pickPath!, _picker.Load == InventoryPicker.LoadState.Loading ? PeopleLocale.Loading.Resolve()
            : !string.IsNullOrEmpty(_picker.Problem) ? _picker.Problem!
            : _picker.Path(PeopleLocale.Inventory.Resolve()));
        _pickRows.ClearAll();
        var tiles = _picker.Tiles(out int choosable);
        if (choosable == 0 && tiles.Count == 0 && _picker.Load == InventoryPicker.LoadState.Loaded)
            ListingStyle.SetText(_pickPath!, PeopleLocale.PickEmpty.Resolve());
        _picker.AddRows(_pickRows, tiles, _pickWidth > 40f ? _pickWidth : 520f);
        _pickView.RefreshValues();
    }

    private void PickTile(PeopleTile tile)
    {
        if (_picker == null || !tile.Enabled)
            return;
        if (_picker.Step(tile))
        {
            _pickView?.ResetToTop();
            return;
        }
        bool banner = _pickBanner;
        _picker.PictureOf(tile, hash =>
        {
            if (!_picking || _pickBanner != banner)
                return;
            if (banner)
            {
                _draft.Banner = hash;
                _draft.BannerPicked = true;
            }
            else
            {
                _draft.Avatar = hash;
                _draft.AvatarPicked = true;
            }
            DropPicker();
            Touched();
        });
    }
}
