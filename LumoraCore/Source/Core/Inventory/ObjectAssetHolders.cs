// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Assets;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core;

public static class ObjectAssetHolders
{
    public const string AssetsName = "Assets";
    public const string DependenciesName = "Dependencies";

    private const string RootAssetsSuffix = " - Assets";
    private const string RootDependenciesSuffix = " - Dependencies";

    // unsaved components travel beside the tree, back into the objects own holder not a second one -xlinka
    internal static Slot For(Slot loaded, string name)
        => loaded.FindChild(name) is { IsDestroyed: false, IsLocalElement: false } own ? own : loaded.AddSlot(name);

    // equipping an avatar out of its wrapper moves the holders whose assets it wears along with it
    // true when the wrapper is left with only leftovers and can go. a wrapper holding anything else stays and the
    // avatar keeps using its holders there -xlinka
    internal static bool TakeAlong(Slot wrapper, Slot avatar, Predicate<Slot> leftover)
    {
        var holders = new List<Slot>();
        foreach (var child in wrapper.Children)
        {
            if (child.IsDestroyed || leftover(child))
                continue;
            if (!IsHolder(child))
                return false;
            holders.Add(child);
        }
        if (holders.Count == 0)
            return true;
        var reached = ReachedFrom(Subtree(avatar), holders);
        bool emptied = true;
        for (int i = 0; i < holders.Count; i++)
        {
            if (reached[i] && holders[i].ParentSlotRef.IsWriteAllowedQuietly())
                holders[i].SetParent(avatar, preserveGlobalTransform: false);
            else
                emptied = false;
        }
        return emptied;
    }

    // " - Assets" once, deleting a holder named the next after itself and the suffix stacked every time -xlinka
    internal static string HolderName(string? name)
    {
        string stem = string.IsNullOrEmpty(name) ? "Slot" : name!;
        while (stem.Length > RootAssetsSuffix.Length && stem.EndsWith(RootAssetsSuffix, StringComparison.Ordinal))
            stem = stem[..^RootAssetsSuffix.Length];
        return stem + RootAssetsSuffix;
    }

    // the holder at the world root this slot is or sits in. what a delete there keeps stays in it, never a new one
    internal static Slot? HolderAround(Slot slot)
    {
        var top = slot;
        while (top.Parent is { IsRootSlot: false } up)
            top = up;
        return IsRootHolder(top) ? top : null;
    }

    // what a delete keeping assets leaves at the root, assets all the way down and nothing else
    internal static bool IsRootHolder(Slot slot)
    {
        if (slot.IsDestroyed || slot.IsLocalElement || slot.IsProtected || slot.IsRootSlot || slot.Parent is not { IsRootSlot: true })
            return false;
        var name = slot.Name.Value ?? string.Empty;
        if (name.Length <= RootAssetsSuffix.Length || !name.EndsWith(RootAssetsSuffix, StringComparison.Ordinal))
            return false;
        foreach (var held in Subtree(slot))
        {
            if (!AssetsOnly(held))
                return false;
        }
        return true;
    }

    internal static void SayStillUsed(Slot kept)
    {
        if (kept.IsDestroyed || kept.World is not { } world)
            return;
        var users = kept.AssetUsersOutside();
        if (users.Count == 0)
            return;
        var first = users[0].ObjectRoot is { IsRootSlot: false } top ? top : users[0];
        string name = kept.Name.Value ?? string.Empty;
        string user = first.Name.Value ?? string.Empty;
        string text = users.Count > 1
            ? KeptMore.WithArgs(name, user, users.Count - 1).Resolve()
            : KeptOne.WithArgs(name, user).Resolve();
        Components.Interaction.ToolNotice.Say(world, KeptTitle.Resolve(), text);
    }

    private static readonly Localization.LocaleText KeptTitle = Localization.LocaleText.Keyed("Assets.Holder.KeptTitle", "Still in use");
    private static readonly Localization.LocaleText KeptOne = Localization.LocaleText.Keyed("Assets.Holder.KeptOne", "{0} stays, {1} still uses what is in it.");
    private static readonly Localization.LocaleText KeptMore = Localization.LocaleText.Keyed("Assets.Holder.KeptMore", "{0} stays, {1} and {2} more still use what is in it.");

    // older saves put asset holders at the root. Remove only holders with no live references;
    // other root slots can be world content - xlinka
    internal static int SweepRoot(World world)
    {
        // load housekeeping, any failure here leaves the world as loaded and never fails the load -xlinka
        try
        {
            return Sweep(world);
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"World '{world?.Name}': the leftover asset holders at the root were left as they are: {ex.Message}");
            return 0;
        }
    }

    private static int Sweep(World world)
    {
        var root = world?.RootSlot;
        if (world == null || root == null || root.IsDestroyed)
            return 0;
        var leftovers = new List<Slot>();
        foreach (var child in root.Children)
        {
            if (IsRootLeftover(child))
                leftovers.Add(child);
        }
        if (leftovers.Count == 0)
            return 0;

        var inside = new HashSet<Slot>();
        foreach (var leftover in leftovers)
            inside.UnionWith(Subtree(leftover));
        var reached = ReachedFrom(Users(root, inside), leftovers);
        int removed = 0;
        for (int i = 0; i < leftovers.Count; i++)
        {
            if (reached[i])
            {
                // one still in use keeps its parts, an old stacked name goes back to one suffix
                var name = leftovers[i].Name;
                string tidy = HolderName(name.Value);
                if (IsRootHolder(leftovers[i]) && name.Value != tidy && name.IsWriteAllowedQuietly())
                    name.Value = tidy;
                continue;
            }
            if (!leftovers[i].MayDestroy())
                continue;
            try
            {
                leftovers[i].Destroy();
                removed++;
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
        Logging.Logger.Log($"World '{world.Name}': removed {removed} of {leftovers.Count} asset holder(s) at the root, the rest still in use");
        return removed;
    }

    private static bool IsRootLeftover(Slot slot)
    {
        if (slot.IsDestroyed || slot.IsLocalElement || slot.IsProtected || slot.LocalChildCount > 0)
            return false;
        var name = slot.Name.Value ?? string.Empty;
        if (name.Length > RootDependenciesSuffix.Length && name.EndsWith(RootDependenciesSuffix, StringComparison.Ordinal))
            return slot.ComponentCount == 0;
        return IsRootHolder(slot);
    }

    // what counts as using a holder, the same as for a delete: a local copy or cache, an open panel and undo's
    // parked slots dont -xlinka
    private static List<Slot> Users(Slot root, HashSet<Slot> inside)
    {
        var users = new List<Slot>();
        var pending = new Stack<Slot>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            var slot = pending.Pop();
            if (slot.IsDestroyed || slot.IsLocalElement || inside.Contains(slot) || (slot.IsPanel && !slot.Persistent.Value)
                || Components.UndoGraveyard.IsGraveyard(slot))
                continue;
            users.Add(slot);
            foreach (var child in slot.Children)
                pending.Push(child);
        }
        return users;
    }

    private static bool IsHolder(Slot slot)
    {
        if (slot.IsLocalElement)
            return false;
        if (slot.Name.Value == DependenciesName && slot.ComponentCount == 0)
            return true;
        bool any = false;
        foreach (var held in Subtree(slot))
        {
            if (!AssetsOnly(held))
                return false;
            any |= held.ComponentCount > 0;
        }
        return any;
    }

    private static bool AssetsOnly(Slot slot)
    {
        foreach (var component in slot.Components)
        {
            if (component is not IAssetProvider && !component.PreserveWithAssets)
                return false;
        }
        return true;
    }

    private static bool[] ReachedFrom(IEnumerable<Slot> sources, List<Slot> holders)
    {
        var holderOf = new Dictionary<Slot, int>();
        for (int i = 0; i < holders.Count; i++)
        {
            foreach (var slot in Subtree(holders[i]))
                holderOf[slot] = i;
        }
        var reached = new bool[holders.Count];
        var pending = new Queue<int>();

        // members only, a slot's parent and children aren't things it uses -xlinka
        void Follow(Worker worker, int from)
        {
            var parentRef = (worker as Slot)?.ParentSlotRef;
            for (int i = 0; i < worker.SyncMemberCount; i++)
            {
                var member = worker.GetSyncMember(i);
                if (member == null || ReferenceEquals(member, parentRef))
                    continue;
                foreach (var target in Worker.CollectMemberReferences(member, assetRefOnly: false, persistentOnly: false))
                {
                    if (SlotOf(target) is { } slot && holderOf.TryGetValue(slot, out int hit) && hit != from && !reached[hit])
                    {
                        reached[hit] = true;
                        pending.Enqueue(hit);
                    }
                }
            }
        }
        void FollowSlot(Slot slot, int from)
        {
            Follow(slot, from);
            foreach (var component in slot.Components)
                Follow(component, from);
        }

        foreach (var slot in sources)
            FollowSlot(slot, -1);
        while (pending.Count > 0)
        {
            int next = pending.Dequeue();
            foreach (var slot in Subtree(holders[next]))
                FollowSlot(slot, next);
        }
        return reached;
    }

    private static Slot? SlotOf(IWorldElement? element)
    {
        for (int depth = 0; element != null && depth < 64; depth++)
        {
            if (element is Slot slot)
                return slot;
            if (element is Component component)
                return component.Slot;
            element = (element as SyncElement)?.Parent;
        }
        return null;
    }

    private static List<Slot> Subtree(Slot top)
    {
        var slots = new List<Slot>();
        var pending = new Stack<Slot>();
        pending.Push(top);
        while (pending.Count > 0)
        {
            var slot = pending.Pop();
            if (slot.IsDestroyed)
                continue;
            slots.Add(slot);
            foreach (var child in slot.Children)
                pending.Push(child);
        }
        return slots;
    }
}
