// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.UI.Worlds;

namespace Lumora.Core.Components.UI;

// the ways in from elsewhere, publish from the inventory, manage from an orb, host as from a saved world, and the
// dash opening on this screen from anywhere
public sealed partial class WorldsScreen
{
    private void ShowPublishPage(string name)
    {
        if (_focus == FieldFocus.Query)
            SetFieldFocus(FieldFocus.None);
        LeaveDetail();
        _page = Page.Publish;
        BrowserParts.SetText(_backName, BrowserParts.Truncate(PublishHeading(name).Resolve(), 40));
        ApplyPageVisibility();
        MarkDirty();
    }

    public void OpenPublishForEntry(InventoryEntry entry) => OpenPublishForItem(entry.Id, entry.Name, entry.ThumbnailHash);

    public void OpenPublishForItem(string itemId, string name, string? picture)
    {
        _ = ContentSlot;
        if (!Lumora.Core.Inventory.IsSignedIn)
        {
            SetStatus(PublishedWorldWords.SignedOut.Resolve(), DashTheme.Warning);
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
        ShowPublishPage(name);
        _publishPage.OpenForSave(itemId, name, picture, here);
    }

    public void OpenManageForWorld(string worldId)
    {
        _ = ContentSlot;
        if (PublishedWorldLookup.Read(worldId)?.World is not { CanEdit: true } info)
        {
            SetStatus(PublishPage.NotOwner.Resolve(), DashTheme.Warning);
            return;
        }
        ShowPublishPage(info.Name);
        _publishPage.OpenForWorld(info, PublishedWorldDoor.OpenHere(info.Id));
    }

    public void OpenHostAs(WorldHostTarget target)
    {
        _ = ContentSlot;
        if (_focus == FieldFocus.Query)
            SetFieldFocus(FieldFocus.None);
        LeaveDetail();
        _page = Page.HostAs;
        BrowserParts.SetText(_backName, BrowserParts.Truncate(HostAsHeading(target.Name).Resolve(), 40));
        ApplyPageVisibility();
        _hostAsPage.Open(target);
        MarkDirty();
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

    // only for a world from your own save or one of your published worlds
    public bool OpenPublishForWorld(World world)
    {
        _ = ContentSlot;
        var account = Lumora.Core.InventorySync.Account;
        if (!string.IsNullOrEmpty(world.SavedItemId) && world.SavedItemAccount == account)
        {
            ShowPublishPage(world.SavedItemName ?? WorldDisplayName(world));
            _publishPage.OpenForSave(world.SavedItemId!, world.SavedItemName ?? WorldDisplayName(world), null, world);
            return true;
        }
        if (!string.IsNullOrEmpty(world.PublishedWorldId) && PublishedWorldLookup.Read(world.PublishedWorldId!)?.World is { CanEdit: true } info)
        {
            ShowPublishPage(info.Name);
            _publishPage.OpenForWorld(info, world);
            return true;
        }
        SetStatus((string.IsNullOrEmpty(world.PublishedWorldId) ? PublishPage.NeedsSave : PublishPage.NotOwner).Resolve(), DashTheme.Warning);
        return false;
    }
}
