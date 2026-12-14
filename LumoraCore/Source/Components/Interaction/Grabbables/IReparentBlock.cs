// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Interaction;

public interface IReparentBlock
{
    bool AllowsReparent(Slot target, Slot newParent);
}

public static class ReparentGuard
{
    public static bool CanReparent(Slot? target, Slot? newParent)
    {
        if (target == null || target.IsDestroyed || target.IsRootSlot)
            return false;
        if (newParent == null || newParent.IsDestroyed)
            return false;
        if (ReferenceEquals(target, newParent) || newParent.IsDescendantOf(target))
            return false;
        if (ReferenceEquals(target.Parent, newParent))
            return false;

        return AskBlocks(target, target, newParent) && AskBlocks(newParent, target, newParent);
    }

    private static bool AskBlocks(Slot from, Slot target, Slot newParent)
    {
        for (var slot = from; slot != null && !slot.IsDestroyed; slot = slot.Parent)
        {
            foreach (var block in slot.GetComponentsImplementing<IReparentBlock>())
            {
                if (block is Component component && (component.IsDestroyed || !component.Enabled.Value))
                    continue;
                if (!block.AllowsReparent(target, newParent))
                    return false;
            }
        }
        return true;
    }
}
