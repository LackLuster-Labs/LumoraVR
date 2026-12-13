// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Interaction;

// ReturnBlockDepth = levels below the blocks own slot, 0 = that slot. nearest block at or above the parent wins
public interface IReleaseReturnBlock
{
    bool BlocksReturn { get; }

    int ReturnBlockDepth { get; }
}

// walk stops at the first block, covering or not, the nearest block decides for its subtree
// also stops at a SearchStop (another rig's boundary). runs once per release
public static class ReleaseReturnGuard
{
    public static bool Blocks(Slot? parent)
    {
        if (Grabber.IsHolderSlot(parent))
            return true;

        int depth = 0;
        for (var slot = parent; slot != null && !slot.IsDestroyed && !slot.IsRootSlot; slot = slot.Parent, depth++)
        {
            var components = slot.Components;
            for (int i = 0; i < components.Count; i++)
            {
                if (components[i] is IReleaseReturnBlock block && !components[i].IsDestroyed)
                    return block.BlocksReturn && depth <= block.ReturnBlockDepth;
            }
            if (slot.GetComponent<SearchStop>() is { IsDestroyed: false } search && search.Enabled.Value)
                return false;
        }
        return false;
    }
}
