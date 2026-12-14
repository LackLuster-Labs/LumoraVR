// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Utility;

[ComponentCategory("Utility/Spawning")]
[SingleInstancePerSlot]
public class DestroyRootMarker : Component
{
    // falls back to the slot itself when nothing above is marked, so a delete never silently does nothing
    public static Slot? FindRoot(Slot? slot)
    {
        if (slot == null)
            return null;

        // nearest not outermost, a marked sub-assembly deletes on its own without escalating to whatever it was dropped into
        var current = slot;
        while (current != null && !current.IsDestroyed)
        {
            if (current.GetComponent<DestroyRootMarker>() != null)
                return current;
            current = current.Parent;
        }
        return slot;
    }
}
