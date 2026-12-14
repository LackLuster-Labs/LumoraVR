// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Utility;

// DestroyWholeObject uses the nearest DestroyRootMarker above the target.
[ComponentCategory("Utility/Buttons")]
public class PressDestroy : ButtonAction
{
    // empty = this slot
    public readonly SyncRef<Slot> Target;

    public readonly Sync<bool> DestroyWholeObject;

    public PressDestroy()
    {
        Target = new SyncRef<Slot>(this);
        DestroyWholeObject = new Sync<bool>(this, false);
    }

    protected override void Pressed(User? actor)
    {
        var target = Target.Target ?? Slot;
        if (target == null || target.IsDestroyed)
            return;

        if (DestroyWholeObject.Value)
            target = DestroyRootMarker.FindRoot(target);

        // never destroy the world root from a button
        if (target == null || target.IsDestroyed || target.IsRootSlot)
            return;

        target.Destroy();
    }
}
