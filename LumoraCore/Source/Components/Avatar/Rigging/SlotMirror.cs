// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Components.Avatar;

// per-frame poll on purpose, the targets local pose depends on this slots world transform AND the target parents
// so a WorldTransformChanged sub on this slot alone drifts like shit when the targets parent moves
[ComponentCategory("Users/Avatar")]
public class SlotMirror : Component
{
    public readonly SyncRef<Slot> DriveTarget = new();

    public readonly Sync<bool> MirrorScale = new();

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);

        var target = DriveTarget.Target;
        if (target == null || target.IsDestroyed) return;

        var parent = target.Parent;
        if (parent != null)
        {
            target.LocalPosition.Value = parent.GlobalPointToLocal(Slot.GlobalPosition);
            target.LocalRotation.Value = parent.GlobalRotation.Inverse * Slot.GlobalRotation;
        }
        else
        {
            target.LocalPosition.Value = Slot.GlobalPosition;
            target.LocalRotation.Value = Slot.GlobalRotation;
        }

        if (MirrorScale.Value)
            target.LocalScale.Value = Slot.LocalScale.Value;
    }
}
