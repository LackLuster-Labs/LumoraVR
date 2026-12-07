// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Interaction;

// blocks the ordinary held menu duplicate in this subtree, other edit paths still get through
[ComponentCategory("Interaction/Grabbables")]
[SingleInstancePerSlot]
public sealed class DuplicateGuard : Component
{
    public static bool Blocks(Slot? slot)
    {
        for (var current = slot; current != null && !current.IsDestroyed; current = current.Parent)
        {
            if (current.GetComponent<DuplicateGuard>() is { IsDestroyed: false } block && block.Enabled.Value)
                return true;
        }
        return false;
    }
}
