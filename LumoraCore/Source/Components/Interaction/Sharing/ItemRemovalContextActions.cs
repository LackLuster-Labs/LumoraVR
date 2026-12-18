// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.UI;

namespace Lumora.Core.Components.Interaction;

[ComponentCategory("Interaction")]
public class ItemRemovalContextActions : ContextMenuOffer
{
    private static readonly float[] RemoveFill = { 0.32f, 0.10f, 0.10f, 0.92f };

    public override void PopulateContextMenu(ContextMenuPage page, ContextMenuContext context)
    {
        var world = World;
        var local = world?.LocalUser;
        if (world == null || local == null || Slot?.ActiveUserRoot?.ActiveUser != local)
            return;

        var item = ItemOf(context?.Target, local);
        if (item == null || !item.MayDestroy())
            return;

        page.AddItem(new ContextMenuItem
        {
            Group = ContextMenuGroup.Content,
            Destructive = true,
            IconPath = "trash",
            Label = InteractionLocale.Remove.Resolve(),
            Detail = OwnerOf(world, item),
            FillColor = RemoveFill,
            OnPressed = _ => Remove(item),
        });
    }

    public static Slot? ItemOf(Slot? hit, User local)
    {
        if (hit == null || hit.IsDestroyed || hit.IsRootSlot || hit.IsLocalElement || hit.ActiveUserRoot != null)
            return null;
        byte owner = hit.ReferenceID.GetUserByte();
        if (!RefIDConstants.IsValidUserByte(owner) || local.HoldsByte(owner))
            return null;
        // another user's body parts can look unowned here (cached root lagging, slot not parented yet),
        // so the walk checks for a user root itself and must end at the world root
        var up = hit;
        for (; up.Parent != null; up = up.Parent)
        {
            if (up.GetComponent<UserRoot>() != null)
                return null;
        }
        if (!up.IsRootSlot)
            return null;
        var item = hit;
        while (item.Parent is { IsRootSlot: false } parent && parent.ReferenceID.GetUserByte() == owner)
            item = parent;
        return item;
    }

    private static string OwnerOf(World world, Slot item)
    {
        byte owner = item.ReferenceID.GetUserByte();
        foreach (var user in world.GetAllUsers())
        {
            if (user.HoldsByte(owner))
                return InteractionLocale.ItemOf(user.UserName.Value).Resolve();
        }
        return InteractionLocale.SomeonesItem.Resolve();
    }

    private static void Remove(Slot item)
    {
        if (item.IsDestroyed)
            return;
        // the ring was built a moment ago, someone may have taken hold of it since - xlinka
        if (DeleteRefusal.Refuses(item))
            return;
        DeleteRefusal.Watch(item);
        try
        {
            item.Destroy();
        }
        catch (UnauthorizedAccessException ex)
        {
            Logging.Logger.Log($"Remove refused for '{item.Name.Value}': {ex.Message}");
            DeleteRefusal.Tell(item);
        }
    }
}
