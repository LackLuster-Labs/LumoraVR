// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components;
using Lumora.Core.Localization;

namespace Lumora.Core;

// the world text a server's config.json and start command take. a host token only reads its owner's inventory and
// the groups they're in, anything else has to go by its published id or it gets no url at all - xlinka
public static class ServerWorldUrl
{
    public static readonly LocaleText Label = "Worlds.CopyUrl".AsLocale("Copy world URL");
    public static readonly LocaleText Copied = "Worlds.CopyUrl.Copied".AsLocale("World URL copied. Paste it into your server's config.json as a world.");
    public static readonly LocaleText Failed = "Worlds.CopyUrl.Failed".AsLocale("Couldn't copy the world URL.");
    public static readonly LocaleText CopiedShort = "Settings.Row.Copied".AsLocale("Copied");
    public static readonly LocaleText FailedShort = "Settings.Row.CopyFailed".AsLocale("Copy failed");

    public static string Published(string worldId) => "published:" + worldId;

    public static string Item(string ownerId, string folderId, string itemId) => $"item:{ownerId}/{folderId}/{itemId}";

    // own and group rows by their place, a group row only when this role may open it. links and the library only
    // when the save is published - xlinka
    public static string? For(in InventoryEntry entry)
    {
        if (entry.Kind != InventoryEntryKind.World || entry.Locked || entry.LinkAccess == InventoryAccess.None)
            return null;
        if (!entry.IsLink)
        {
            if (entry.OwnerId == null)
                return InventorySync.Account is { Length: > 0 } me ? Item(me, entry.FolderId, entry.Id) : null;
            if (IsGroup(entry.OwnerId))
                return Item(entry.OwnerId, entry.FolderId, entry.Id);
        }
        return FromItem(entry.TargetId);
    }

    public static string? For(World? world)
    {
        if (world == null || world.IsDestroyed || Management.WorldManager.IsLocalHome(world))
            return null;
        if (world.PublishedWorldId is { Length: > 0 } published)
            return PublishedWorldLookup.Read(published)?.Gone == true ? null : Published(published);
        string? account = InventorySync.Account;
        if (string.IsNullOrEmpty(world.SavedItemId) || string.IsNullOrEmpty(account) || world.SavedItemAccount != account)
            return null;
        string owner = world.SavedItemOwner is { Length: > 0 } group && IsGroup(group) ? group : account;
        return Item(owner, world.SavedItemFolder is { Length: > 0 } folder ? folder : Inventory.Root, world.SavedItemId!);
    }

    // an orb can't tell what the holder's role in a group allows, so a group's orb goes by its published id - xlinka
    public static string? For(WorldLink link)
    {
        switch (link.Kind.Value)
        {
            case WorldLinkKind.PublishedWorld:
                return link.PublishedWorldId.Value is { Length: > 0 } id && !link.IsRemoved ? Published(id) : null;
            case WorldLinkKind.SavedItem:
                string item = link.ItemId.Value;
                if (item.Length == 0)
                    return null;
                if (link.ItemOwner.Value is { Length: > 0 } owner && owner == InventorySync.Account)
                    return Item(owner, link.ItemFolder.Value is { Length: > 0 } folder ? folder : Inventory.Root, item);
                return FromItem(item);
            default:
                return null;
        }
    }

    // false when there's no clipboard here or it threw - xlinka
    public static bool Copy(string text)
    {
        var clipboard = Engine.Current?.InputInterface?.ClipboardText;
        if (clipboard == null || string.IsNullOrEmpty(text))
            return false;
        try
        {
            clipboard.SetText(text);
            return true;
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"ServerWorldUrl: clipboard refused it: {ex.Message}");
            return false;
        }
    }

    private static bool IsGroup(string ownerId)
        => ownerId.StartsWith("G-", StringComparison.Ordinal) && ownerId != Inventory.LibraryId;

    private static string? FromItem(string itemId)
        => PublishedWorldLookup.TryReadItem(itemId, out var worldId) && !string.IsNullOrEmpty(worldId) ? Published(worldId!) : null;
}
