// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Interaction;

// Blocks ordinary held-menu duplication in this subtree, not other edit paths.
[ComponentCategory("Interaction/Grabbables")]
[SingleInstancePerSlot]
public sealed class DuplicateBlock : Component
{
    public static bool Blocks(Slot? slot)
    {
        for (var current = slot; current != null && !current.IsDestroyed; current = current.Parent)
        {
            if (current.GetComponent<DuplicateBlock>() is { IsDestroyed: false } block && block.Enabled.Value)
                return true;
        }
        return false;
    }
}
