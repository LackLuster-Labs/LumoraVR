// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Scripting;

internal static class ScriptSlotWrites
{
    public static void Editable(ScriptContext ctx, Slot slot, string what)
    {
        if (slot.IsRootSlot || slot.IsProtected)
            throw new UnauthorizedAccessException($"scripts cannot {what} the world root or a protected slot");
        if (slot.ActiveUserRoot is { } root && ReferenceEquals(root.Slot, slot))
            throw new UnauthorizedAccessException($"scripts cannot {what} a person's own root");
    }

    public static void Write<T>(ScriptContext ctx, Slot slot, IField<T> field, T value)
    {
        Editable(ctx, slot, "change");
        ScriptWrites.Write(ctx, field, value);
    }

    public static void SetPersistent(ScriptContext ctx, Slot slot, bool persistent)
    {
        Editable(ctx, slot, "change");
        ScriptWrites.Write(ctx, slot.Persistent, persistent);
    }

    public static void SetChildIndex(ScriptContext ctx, Slot slot, int index)
    {
        var parent = slot.Parent;
        if (parent == null)
        {
            ctx.Fail($"{ScriptReads.Named(slot)} has no parent to be ordered under");
            return;
        }
        int at = ChildIndexOf(parent, slot);
        if (at < 0)
            return;
        // swaps with the child already there, an index outside the children is refused -xlinka
        var children = parent.Children;
        if (index < 0 || index >= children.Count)
        {
            ctx.Fail($"index {index} is outside the {children.Count} children of {ScriptReads.Named(parent)}");
            return;
        }
        if (index == at)
            return;
        Editable(ctx, slot, "move");
        ScriptWrites.Check(ctx, slot.OrderOffset);
        var writes = new List<(Slot Slot, long Offset)>();
        if (!parent.PlanChildSwap(slot, children[index], writes, sibling => Renumberable(ctx, sibling)))
            throw new UnauthorizedAccessException("swapping there would renumber a sibling the script may not change");
        foreach (var (moved, offset) in writes)
            ScriptWrites.Write(ctx, moved.OrderOffset, offset);
    }

    private static bool Renumberable(ScriptContext ctx, Slot slot)
    {
        try
        {
            Editable(ctx, slot, "move");
            ScriptWrites.Check(ctx, slot.OrderOffset);
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static int ChildIndexOf(Slot parent, Slot slot)
    {
        var children = parent.Children;
        for (int i = 0; i < children.Count; i++)
        {
            if (ReferenceEquals(children[i], slot))
                return i;
        }
        return -1;
    }

    // all children checked before any get destroyed so a refusal changes nothing. the child the script stands in goes
    // the way its own slot goes under Destroy, once the run ends
    public static void DestroyChildren(ScriptContext ctx, Slot parent, bool keepAssets)
    {
        Editable(ctx, parent, "clear");
        var children = new List<Slot>();
        Slot? own = null;
        foreach (var child in parent.Children)
        {
            if (!ScriptReads.Visible(ctx, child))
                continue;
            if (ScriptWrites.HoldsSelf(ctx, child))
                own = child;
            else
                children.Add(child);
        }
        if (children.Count == 0 && own == null)
            return;
        foreach (var child in children)
        {
            if (keepAssets)
                CheckTakeApart(ctx, child);
            else
                ScriptWrites.CheckDestroy(ctx, child);
        }
        if (own != null)
        {
            if (keepAssets)
                CheckTakeApart(ctx, own, own: true);
            else
                ScriptWrites.CheckDestroy(ctx, own, own: true);
            ctx.DestroyOwn(own, keepAssets);
        }
        if (children.Count == 0)
            return;
        if (!keepAssets)
        {
            foreach (var child in children)
            {
                if (!child.IsDestroyed)
                    child.Destroy();
            }
            return;
        }
        var around = ObjectAssetHolders.HolderAround(parent);
        var holder = around ?? AssetHolder(ctx, parent.Name.Value);
        foreach (var child in children)
        {
            if (!child.IsDestroyed)
                child.DestroyPreservingAssets(holder);
        }
        if (around == null)
            DropIfEmpty(holder);
    }

    public static void DestroyKeepingAssets(ScriptContext ctx, Slot slot)
    {
        if (ScriptWrites.HoldsSelf(ctx, slot))
        {
            CheckTakeApart(ctx, slot, own: true);
            ctx.DestroyOwn(slot, keepAssets: true);
            return;
        }
        CheckTakeApart(ctx, slot);
        TakeApart(ctx, slot);
    }

    internal static void DestroyOwnKeepingAssets(ScriptContext ctx, Slot slot)
    {
        CheckTakeApart(ctx, slot, own: true);
        TakeApart(ctx, slot);
    }

    // a holder or something in one keeps what is still used where it is, no second holder named after the first
    private static void TakeApart(ScriptContext ctx, Slot slot)
    {
        if (ObjectAssetHolders.HolderAround(slot) != null)
        {
            slot.DestroyPreservingAssets();
            return;
        }
        var holder = AssetHolder(ctx, slot.Name.Value);
        slot.DestroyPreservingAssets(holder);
        DropIfEmpty(holder);
    }

    private static void CheckTakeApart(ScriptContext ctx, Slot slot, bool own = false)
    {
        ScriptWrites.CheckPark(ctx, slot, own);
        var registry = ctx.World.SlotRegistry;
        var pending = new Stack<Slot>();
        pending.Push(slot);
        while (pending.Count > 0)
        {
            var current = pending.Pop();
            if (current.IsProtected || ScriptWrites.AnotherPersons(ctx, current))
                throw new UnauthorizedAccessException("scripts cannot destroy a protected slot or anything in someone else's body or hands");
            if (registry != null && !registry.MayRemove(current.ReferenceID))
                throw new UnauthorizedAccessException("something under the slot is not the script's to destroy");
            ScriptWrites.Check(ctx, current.ParentSlotRef);
            foreach (var component in current.Components)
            {
                if (!component.IsDestroyed && !current.MayRemoveComponent(component))
                    throw new UnauthorizedAccessException("something under the slot is not the script's to destroy");
            }
            foreach (var child in current.Children)
                pending.Push(child);
        }
    }

    private static Slot AssetHolder(ScriptContext ctx, string? name)
    {
        string holderName = ObjectAssetHolders.HolderName(name);
        var root = ctx.World.RootSlot;
        return ScriptWrites.MakeUnder(ctx, root, 1, () => root.AddSlot(holderName));
    }

    private static void DropIfEmpty(Slot holder)
    {
        if (!holder.IsRootSlot && !holder.IsDestroyed && holder.ChildCount == 0 && holder.LocalChildCount == 0
            && holder.ComponentCount == 0)
            holder.Destroy();
    }
}
