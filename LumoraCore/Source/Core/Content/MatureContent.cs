// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Localization;
using Lumora.Core.Persistence;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core;

// in a session that isn't 18+ a slot marked 18+ is cut with everything under it and the rest loads, only a marked root
// refuses the whole thing. every check fails OPEN, one that throws loads the thing as it is -xlinka
public static class MatureContent
{
    public static bool Allows(World? world) => Allows(world, ask: true);

    // ask false skips the published world lookup, the sync thread passes false
    internal static bool Allows(World? world, bool ask)
    {
        if (world == null || world.IsUserspace || Management.WorldManager.IsLocalHome(world))
            return false;
        if (world.SessionMature || world.Session?.Metadata?.Mature == true)
            return true;
        if (!ask)
            return false;
        string id = world.RootSlot?.GetComponent<WorldSettings>()?.PublishedFrom.Value ?? string.Empty;
        return id.Length > 0 && PublishedWorldLookup.Read(id)?.World?.Mature == true;
    }

    // the save's own 18+ switch is read off the tree, its WorldSettings doesn't exist yet
    internal static bool LoadsMature(World world, DataTreeDictionary tree)
        => !Management.WorldManager.IsLocalHome(world) && (world.LoadsAsMature || Allows(world, ask: false) || MatureTree.WorldSaysMature(tree));

    public static bool Marked(Slot? slot) => slot?.GetComponent<ItemInfo>() is { IsDestroyed: false } info && info.Mature.Value;

    // still in the world file and written back by every save, ItemInfoScan can't see them
    public static int PartsLeftOut(World? world) => world == null ? 0 : LeftOutParts.CountIn(world);

    public static bool Inside(Slot? slot)
    {
        for (var at = slot; at != null; at = at.Parent)
        {
            if (Marked(at))
                return true;
        }
        return false;
    }

    // null = refused whole. world thread
    internal static DataTreeDictionary? ForLoad(World world, DataTreeDictionary item)
    {
        MatureTree.Cut cut;
        try
        {
            if (Allows(world))
                return item;
            cut = MatureTree.Item(item);
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"18+: checking a load failed, it loads as it is: {ex.Message}");
            return item;
        }
        if (cut.Whole)
        {
            LumoraLogger.Log($"18+: refused a load into '{world.Name}', its root is marked 18+");
            Tell(world, ItemInfoLocale.MatureRefused);
            return null;
        }
        if (cut.Parts > 0)
        {
            LumoraLogger.Log($"18+: left {cut.Parts} part(s) out of a load into '{world.Name}'");
            Tell(world, ItemInfoLocale.MatureLeftOut(cut.Parts));
        }
        return cut.Tree;
    }

    // avatar = also refuse when a cut part holds the AvatarForm
    public static bool RefusesWhole(World world, DataTreeDictionary item, bool avatar = false)
    {
        try
        {
            if (Allows(world))
                return false;
            var cut = MatureTree.Item(item);
            return cut.Whole || (avatar && cut.Avatar);
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"18+: checking a load failed, it loads as it is: {ex.Message}");
            return false;
        }
    }

    // false = refused whole. world thread
    internal static bool MayCopy(Slot source, World into)
    {
        try
        {
            if (Allows(into) || !Inside(source))
                return true;
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"18+: checking a copy failed, it copies as it is: {ex.Message}");
            return true;
        }
        LumoraLogger.Log($"18+: refused a copy of '{source.Name.Value}', it is marked 18+");
        Tell(into, ItemInfoLocale.MatureRefused);
        return false;
    }

    internal static bool CutsCopies(World into)
    {
        try
        {
            return !Allows(into);
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static void TellLeftOut(World? world, int parts) => Tell(world, ItemInfoLocale.MatureLeftOut(parts));

    // a world load runs before the host has a body, the card waits for one
    internal static void TellLeftOutOnArrival(World world, int parts, int tries = 600)
    {
        if (world.IsDisposed)
            return;
        if (world.LocalUser?.Root?.Slot == null && tries > 0)
        {
            world.RunInUpdates(5, () => TellLeftOutOnArrival(world, parts, tries - 5));
            return;
        }
        Tell(world, ItemInfoLocale.MatureLeftOut(parts));
    }

    // local user's own actions only, a graph spawning the same thing every frame would spam the card
    private static void Tell(World? world, LocaleText text)
    {
        if (world == null || world.IsDisposed)
            return;
        var actor = Lumora.Warden.PermissionEngine.CurrentActor;
        if (actor != null && !ReferenceEquals(actor, world.LocalUser))
            return;
        world.RunSynchronously(() => ToolNotice.Say(world, ItemInfoLocale.MatureNoticeTitle.Resolve(), text.Resolve()));
    }
}
