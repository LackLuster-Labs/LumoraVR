// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Core.Localization;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI.Market;

// a form in the market window, built on the worlds sheets so both read the same. a picture is picked out of the
// inventory in place, the same picker the world publish page has
internal abstract class MarketSheet : WorldSheet
{
    public static readonly color Hue = ActionColour.Of(ActionColour.Market);

    protected static readonly LocaleText ChoosePicture = "Market.Publish.Picture.Choose".AsLocale("Choose picture");
    private static readonly LocaleText PickerEmpty = "Market.Publish.Picture.Empty".AsLocale("Nothing with a picture here.");

    protected readonly MarketScreen Window;
    private readonly PeoplePictureCache _pictures;
    private readonly InventoryPicker _picker;
    private Action<string>? _took;

    protected bool Picking => _took != null;

    protected MarketSheet(MarketScreen screen, Dashboard dash, Slot host, string name) : base(screen, dash, host, name)
    {
        Window = screen;
        var pictures = screen.Slot.AddSlot(name + "Pictures");
        pictures.ActiveSelf.Value = false;
        _pictures = new PeoplePictureCache(pictures);
        _picker = new InventoryPicker(() => new CloudInventorySource(), () => screen.World, () => Picking, () =>
        {
            if (Picking)
                Rebuild();
        });
        View.Templates.MapKind(PeopleScreen.KindTiles, new PeopleTileRowTemplate(Fonts, TilePress, _pictures, dash.IconProvider("files"), dash.IconProvider("back"), dash.IconProvider));
    }

    protected override void AddTemplates(ListingTemplateMapper mapper)
    {
        mapper.Map<MarketNotice>(new MarketNoticeTemplate(Dash, Fonts) { Fit = Fit });
        mapper.Map<MarketSpinStrip>(new MarketSpinStripTemplate(Dash, Fonts) { Fit = Fit });
        mapper.Map<MarketTabs>(new MarketTabsTemplate(Dash, Fonts) { Fit = Fit });
        mapper.Map<MarketLine>(new MarketLineTemplate(Dash, Fonts) { Fit = Fit });
    }

    public override void Tick()
    {
        base.Tick();
        if (_pictures.Settle())
            View.RefreshValues();
    }

    // the row is still writing its own text when it calls back, a rebuild has to wait an update
    protected void RebuildSoon() => Screen.World?.RunInUpdates(1, Rebuild);

    // a second press puts the picker away again
    protected void PickPicture(Action<string> took)
    {
        _took = _took == null ? took : null;
        if (_took != null)
            _picker.Open(items: false);
        Rebuild();
    }

    protected void ComposePicker()
    {
        if (!Picking)
            return;
        var tiles = _picker.Tiles(out int choosable);
        bool loading = _picker.Load == InventoryPicker.LoadState.Loading;
        string said = loading ? PeopleLocale.Loading.Resolve() : _picker.Problem ?? (choosable == 0 ? PickerEmpty.Resolve() : string.Empty);
        Rows.AddRoot(new ListingLabel("path", LocaleText.Plain(_picker.Path(ChoosePicture.Resolve())), () => said));
        if (!loading)
            _picker.AddRows(Rows, tiles, Fit.Measured ? Fit.Width : 800f);
    }

    private void TilePress(Button button, ListingRow row, int index) => button.Clicked += (_, _) =>
    {
        if (row.Item is not PeopleTileRowItem tiles || index >= tiles.Tiles.Count || _took == null)
            return;
        var tile = tiles.Tiles[index];
        if (_picker.Step(tile))
            return;
        var took = _took;
        _picker.PictureOf(tile, hash =>
        {
            _took = null;
            took(hash);
            Rebuild();
        });
    };

    protected static string F(LocaleText text, params object[] args) => text.WithArgs(args).Resolve();
}
