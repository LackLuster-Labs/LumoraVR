// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Helio.UI.Listing;
using Lumora.Core.Components.UI.Worlds;
using Lumora.Core.Localization;
using Lumora.Core.Math;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI;

// sheets stand beside the rows in the window and by themselves in the simple menu, each is built the first time
// its asked for - xlinka
public sealed partial class WorldsScreen : ISheetHost
{
    private const float SheetPad = 16f;

    private Slot? _sheetHost;
    private BigTitleRow? _sheetHead;
    private Slot? _sheetArea;
    private WorldSheet? _sheet;
    private LocaleText _sheetTitle;
    private LocaleText _sheetLine;
    private float2 _sheetLaid;
    private float _sheetFoot = -1f;

    private CreatePage? _createPage;
    private HostAsPage? _hostAsPage;
    private PublishPage? _publishPage;

    internal bool SheetUp => _sheet != null;
    // true = no sheet up. the simple menu has lists of its own so it closes this screen then
    internal bool Browsing => _sheet == null;
    // set when the publish sheet closes, the simple menu then opens the list with your own worlds
    internal bool ListsMine { get; private set; }

    internal WorldSheet? Sheet => _sheet;
    internal BigTitleRow? SheetHead => _sheetHead;

    private CreatePage TheCreate()
    {
        if (_createPage == null)
        {
            _createPage = new CreatePage(this, _dashboard!, _sheetArea!);
            _createPage.Hosted = Started;
        }
        return _createPage;
    }

    private HostAsPage TheHostAs()
    {
        if (_hostAsPage == null)
        {
            _hostAsPage = new HostAsPage(this, _dashboard!, _sheetArea!);
            _hostAsPage.Hosted = name => Started(HostedWord.WithArgs(name).Resolve());
        }
        return _hostAsPage;
    }

    private PublishPage ThePublish()
    {
        if (_publishPage == null)
        {
            _publishPage = new PublishPage(this, _dashboard!, _sheetArea!);
            _publishPage.Changed = () => Feed.Again(QuickWorldFeed.List.Mine);
            _publishPage.Closed = said =>
            {
                ListsMine = true;
                DropSheet();
                if (!InMenu)
                    ThePage().ShowMineAnew();
                Say(said);
            };
        }
        return _publishPage;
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
        var home = InMenu ? ContentSlot : _page?.Room;
        if (_sheetHost != null && home != null && !ReferenceEquals(_sheetHost.Parent, home))
            Canvas.Move(_sheetHost, home);
        _sheetLaid = float2.Zero;
    }

    private void ShowSheet(WorldSheet sheet, in LocaleText title, in LocaleText line)
    {
        if (!InMenu)
            ThePage();
        PlaceSheets();
        if (_sheet != null && !ReferenceEquals(_sheet, sheet))
            _sheet.Hide();
        _sheet = sheet;
        _sheetTitle = title;
        _sheetLine = line;
        ListsMine = false;
        ListingStyle.SetActive(_sheetHost!, true);
        if (!InMenu)
            _page!.CoverWith(sheet: true);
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
    }

    // true when a sheet was open
    internal bool CloseSheet()
    {
        if (_sheet == null)
            return false;
        DropSheet();
        if (!InMenu)
            _page?.CoverWith(sheet: false);
        return true;
    }

    // goes to the open list because the new session is in it
    private void Started(string said)
    {
        DropSheet();
        if (!InMenu)
            ThePage().PickList(QuickWorldFeed.List.Open);
        Say(said);
    }

    private void PaintSheetHead() => _sheetHead!.Set(_sheetTitle.Resolve(), _sheetLine.Resolve(), back: true);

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
        float foot = InMenu ? 0f : _page?.Foot ?? 0f;
        // up to 101 wide means it was never laid out yet
        if (rect.width <= 101f || rect.width == _sheetLaid.x && rect.height == _sheetLaid.y && foot == _sheetFoot)
            return;
        _sheetLaid = new float2(rect.width, rect.height);
        _sheetFoot = foot;
        _sheetHead!.Layout(rect.width - WorldSheet.Side * 2f);
        float top = SheetPad + _sheetHead.Height;
        SettingsUI.SetOffsets(SettingsUI.Rect(_sheetHead.Slot), new float2(WorldSheet.Side, -top), new float2(-WorldSheet.Side, -SheetPad));
        SettingsUI.SetOffsets(SettingsUI.Rect(_sheetArea!), new float2(0f, foot), new float2(0f, -(top + 12f)));
        Slot.GetComponentInParents<Canvas>()?.MarkLayoutDirty();
    }

    internal void Redraw() => MarkDirty();

    void ISheetHost.Redraw() => MarkDirty();

    public override void SwapLines(Dictionary<string, string> keys)
    {
        if (_sheet == null)
            return;
        PaintSheetHead();
        _sheet.Reword();
    }

    public void OpenNewWorld()
    {
        // reading ContentSlot builds a never-shown screen, without it every field is null
        _ = ContentSlot;
        var page = TheCreate();
        ShowSheet(page, WorldsLocale.CreateTitle, CreatePage.Line);
        page.Open();
    }

    public void OpenCreateForGroup(GroupHosting group, string groupName, string worldName, WorldMode mode)
    {
        if (group == null || string.IsNullOrEmpty(group.GroupId))
            return;
        _ = ContentSlot;
        var page = TheCreate();
        ShowSheet(page, WorldsLocale.CreateTitle, LocaleText.Plain(groupName ?? string.Empty));
        page.OpenFor(group, groupName ?? string.Empty, worldName, mode);
    }

    public void OpenHostAs(WorldHostTarget target)
    {
        _ = ContentSlot;
        var page = TheHostAs();
        ShowSheet(page, HostAsPage.Title, LocaleText.Plain(target.Name));
        page.Open(target);
    }

    public void OpenPublishForEntry(InventoryEntry entry) => OpenPublishForItem(entry.Id, entry.Name, entry.ThumbnailHash);

    public void OpenPublishForItem(string itemId, string name, string? picture)
    {
        _ = ContentSlot;
        if (!Lumora.Core.Inventory.IsSignedIn)
        {
            Say(PublishedWorldWords.SignedOut.Resolve(), warn: true);
            return;
        }
        World? here = null;
        var manager = Manager;
        if (manager != null)
        {
            foreach (var world in manager.Worlds)
            {
                if (world != null && !world.IsDestroyed && world.IsAuthority && world.SavedItemId == itemId)
                    here = world;
            }
        }
        var page = ShowPublish(name);
        page.OpenForSave(itemId, name, picture, here);
    }

    public void OpenManageForWorld(string worldId)
    {
        _ = ContentSlot;
        if (PublishedWorldLookup.Read(worldId)?.World is not { CanEdit: true } info)
        {
            Say(PublishPage.NotOwner.Resolve(), warn: true);
            return;
        }
        ShowPublish(info.Name).OpenForWorld(info, PublishedWorldDoor.OpenHere(info.Id));
    }

    private PublishPage ShowPublish(string name)
    {
        var page = ThePublish();
        ShowSheet(page, PublishPage.Title, LocaleText.Plain(name));
        return page;
    }

    // only for a world from your own save or one of your published worlds
    public bool OpenPublishForWorld(World world)
    {
        _ = ContentSlot;
        var account = Lumora.Core.InventorySync.Account;
        if (!string.IsNullOrEmpty(world.SavedItemId) && world.SavedItemAccount == account)
        {
            string name = world.SavedItemName ?? Management.WorldManager.DisplayName(world);
            ShowPublish(name).OpenForSave(world.SavedItemId!, name, null, world);
            return true;
        }
        if (!string.IsNullOrEmpty(world.PublishedWorldId) && PublishedWorldLookup.Read(world.PublishedWorldId!)?.World is { CanEdit: true } info)
        {
            ShowPublish(info.Name).OpenForWorld(info, world);
            return true;
        }
        Say((string.IsNullOrEmpty(world.PublishedWorldId) ? PublishPage.NeedsSave : PublishPage.NotOwner).Resolve(), warn: true);
        return false;
    }

    // opens the dash on this screen from anywhere, then runs the rest on the dash's thread
    public static void InDash(Action<WorldsScreen> then)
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
            var board = dash.Dashboard;
            if (board == null)
                return;
            foreach (var screen in board.Screens)
            {
                if (screen is not WorldsScreen worlds)
                    continue;
                board.SwitchTo(worlds);
                then(worlds);
                return;
            }
        });
    }
}
