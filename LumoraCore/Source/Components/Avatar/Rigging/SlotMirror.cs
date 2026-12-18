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
        if (target == null || target.IsDestroyed || !KeepsPose(target)) return;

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

    // the pose is synced, so one machine writes it and everyone else shows that one. the person whose body it is on, or
    // for a loose one whoever made the mirror, the host once they left. a mirror on someone's avatar went through the
    // whole gate every frame on every other machine and got refused, a loose one let every builder write their own
    // view of it - xlinka
    private bool KeepsPose(Slot target)
    {
        var world = World;
        if (world == null)
            return false;
        if (target.ActiveUserRoot is { } holder)
            return holder.ActiveUser == world.LocalUser;
        if (IsMintedHere)
            return true;
        if (!world.IsAuthority || ReferenceID.IsNull)
            return false;
        byte maker = ReferenceID.GetUserByte();
        return !RefIDConstants.IsValidUserByte(maker) || world.UserHoldingByte(maker) == null;
    }
}
