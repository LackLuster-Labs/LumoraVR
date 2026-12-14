// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Interaction;

[ComponentCategory("Interaction/Grabbables")]
[SingleInstancePerSlot]
public sealed class DestroyGuard : Component
{
    public static bool Blocks(Slot? slot)
    {
        for (var current = slot; current != null && !current.IsDestroyed; current = current.Parent)
        {
            if (current.GetComponent<DestroyGuard>() is { IsDestroyed: false } block && block.Enabled.Value)
                return true;
        }
        return false;
    }
}
