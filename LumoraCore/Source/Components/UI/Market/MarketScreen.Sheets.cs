// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Components.UI.Market;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// the publishing side of the market: publish, your store and its first step. each sheet is built the first time its
// asked for and covers the browsing underneath until it closes - xlinka
public sealed partial class MarketScreen : ISheetHost
{
    private const float SheetPad = 16f;

    private static readonly LocaleText MineTitle = "Market.Mine.Title".AsLocale("My store");
    private static readonly LocaleText SetupTitle = "Market.Setup.Title".AsLocale("Make your store");
    private static readonly LocaleText SetupLine = "Market.Setup.Line".AsLocale("One step, then you can publish");
    private static readonly LocaleText EditTitle = "Market.Publish.EditTitle".AsLocale("Edit listing");

    private Slot? _sheetHost;
    private BigTitleRow? _sheetHead;
    private Slot? _sheetArea;
    private MarketSheet? _sheet;
    private LocaleText _sheetTitle;
    private LocaleText _sheetLine;
    private float2 _sheetLaid;

    private MarketPublishPage? _publishPage;
    private MarketMinePage? _minePage;
    private MarketStoreSetup? _setupPage;
    // what the first step or an edit steps back to
    private MarketSheet? _backTo;
    private bool _itemFromMine;
    private LocaleText _backTitle;
    private LocaleText _backLine;

    internal bool SheetUp => _sheet != null;
    internal MarketSheet? Sheet => _sheet;
    internal BigTitleRow? SheetHead => _sheetHead;

    void ISheetHost.Redraw() => MarkDirty();

    private MarketPublishPage ThePublish()
    {
        if (_publishPage == null)
        {
            _publishPage = new MarketPublishPage(this, _dashboard!, _sheetArea!);
            _publishPage.MakeStorePressed = () => OpenSetup(_publishPage);
            _publishPage.Published = _ => _minePage?.Reload();
        }
        return _publishPage;
    }

    private MarketMinePage TheMine()
    {
        if (_minePage == null)
        {
            _minePage = new MarketMinePage(this, _dashboard!, _sheetArea!);
            _minePage.NoStore = () => OpenSetup(_minePage);
            _minePage.OpenListing = OpenOwnListing;
        }
        return _minePage;
    }

    private MarketStoreSetup TheSetup()
    {
        if (_setupPage == null)
        {
            _setupPage = new MarketStoreSetup(this, _dashboard!, _sheetArea!);
            _setupPage.Made = StoreMade;
        }
        return _setupPage;
    }

    private void BuildSheets(Slot root)
    {
        _sheetHost = SettingsUI.Fill(root, "Sheet");
        _sheetHost.OrderOffset.Value = 10;
        var head = SettingsUI.Child(_sheetHost, "Head", new float2(0f, 1f), new float2(1f, 1f), float2.Zero, float2.Zero);
        _sheetHead = new BigTitleRow(_dashboard!, head, () => CloseSheet());
        _sheetArea = SettingsUI.Fill(_sheetHost, "Area");
        _sheetHost.ActiveSelf.Value = false;
    }

    private void PlaceSheets()
    {
        var home = SheetHome;
        if (_sheetHost != null && home != null && !ReferenceEquals(_sheetHost.Parent, home))
            Canvas.Move(_sheetHost, home);
        _sheetLaid = float2.Zero;
    }

    private void ShowSheet(MarketSheet sheet, in LocaleText title, in LocaleText line)
    {
        PlaceSheets();
        if (_sheet != null && !ReferenceEquals(_sheet, sheet))
            _sheet.Hide();
        _sheet = sheet;
        _sheetTitle = title;
        _sheetLine = line;
        ListingStyle.SetActive(_sheetHost!, true);
        ShowView();
        PaintSheetHead();
        LaySheet();
        Slot.GetComponentInParents<Canvas>()?.MarkLayoutDirty();
    }

    private void DropSheet()
    {
        if (_sheet == null)
            return;
        if (TextInput.Focused is { IsDestroyed: false } typing)
            typing.Unfocus();
        _sheet.Hide();
        _sheet = null;
        ListingStyle.SetActive(_sheetHost!, false);
        ShowView();
    }

    // every sheet goes, the step back too
    private void PutSheetsAway()
    {
        _backTo = null;
        DropSheet();
    }

    // true when a sheet was open. the first step steps back to what opened it
    internal bool CloseSheet()
    {
        if (_sheet == null)
            return false;
        if (_backTo is { } back)
        {
            _backTo = null;
            ShowSheet(back, _backTitle, _backLine);
            return true;
        }
        DropSheet();
        return true;
    }

    private void PaintSheetHead() => _sheetHead!.Set(_sheetTitle.Resolve(), _sheetLine.Resolve(), back: true, search: false);

    private void TickSheets()
    {
        if (_sheet == null)
            return;
        LaySheet();
        _sheet.Tick();
    }

    internal void LaySheet()
    {
        var rect = SettingsUI.Rect(_sheetHost!).ArrangedRect;
        // up to 101 wide means it was never laid out yet
        if (rect.width <= 101f || rect.width == _sheetLaid.x && rect.height == _sheetLaid.y)
            return;
        _sheetLaid = new float2(rect.width, rect.height);
        _sheetHead!.Layout(rect.width - WorldSheet.Side * 2f);
        float top = SheetPad + _sheetHead.Height;
        SettingsUI.SetOffsets(SettingsUI.Rect(_sheetHead.Slot), new float2(WorldSheet.Side, -top), new float2(-WorldSheet.Side, -SheetPad));
        SettingsUI.SetOffsets(SettingsUI.Rect(_sheetArea!), float2.Zero, new float2(0f, -(top + 12f)));
        Slot.GetComponentInParents<Canvas>()?.MarkLayoutDirty();
    }

    // OPENING

    // from = the inventory row it was just spawned from
    public void OpenPublishForSlot(Slot held, InventoryEntry? from = null)
    {
        _ = ContentSlot;
        var page = ThePublish();
        ShowSheet(page, MarketPublishPage.Title, LocaleText.Plain(from?.Name ?? held.Name.Value ?? string.Empty));
        page.OpenForSlot(held, from);
    }

    internal void OpenMine(MarketMinePage.Part part = MarketMinePage.Part.Listings)
    {
        _ = ContentSlot;
        var page = TheMine();
        ShowSheet(page, MineTitle, LocaleText.Empty);
        page.Open(part);
    }

    // a row of My store opens your own page of it, Back comes back here
    private void OpenOwnListing(MarketDetail listing)
    {
        Feed.Know(listing);
        OpenItem(listing);
        _itemFromMine = true;
    }

    // Edit store on your own store page
    private void EditStore() => OpenMine(MarketMinePage.Part.Details);

    private void StepFrom(MarketSheet back)
    {
        _backTo = back;
        _backTitle = _sheetTitle;
        _backLine = _sheetLine;
    }

    internal void OpenEdit(MarketDetail listing)
    {
        var page = ThePublish();
        StepFrom(TheMine());
        ShowSheet(page, EditTitle, LocaleText.Plain(listing.Name));
        page.OpenForListing(listing);
    }

    private void OpenSetup(MarketSheet back)
    {
        StepFrom(back);
        var page = TheSetup();
        ShowSheet(page, SetupTitle, SetupLine);
        page.Open();
    }

    internal void NameMine(MarketStore store) => _sheetLine = LocaleText.Plain("@" + store.Handle);

    internal void RepaintHead() => PaintSheetHead();

    private void StoreMade(MarketStore store)
    {
        var back = _backTo;
        _backTo = null;
        if (back == _publishPage && _publishPage != null)
        {
            ShowSheet(_publishPage, _backTitle, _backLine);
            _publishPage.StoreMade();
        }
        else
            OpenMine();
        Say(MarketStoreSetup.MadeWord.WithArgs(store.Name).Resolve());
    }

    // opens the dash on this screen from anywhere, the window or the big menu's tab, then runs the rest on the dash's
    // thread
    public static void InDash(Action<MarketScreen> then)
    {
        var dash = UserspaceDashboard.LocalInstance;
        var world = dash?.World;
        if (dash == null || world == null || world.IsDisposed)
            return;
        world.RunSynchronously(() =>
        {
            if (dash.IsDestroyed)
                return;
            dash.Open();
            Open(dash.Dashboard, then);
        });
    }
}
