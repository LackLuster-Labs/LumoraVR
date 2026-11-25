// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Components.Utility;

[ComponentCategory("Utility/Transforms")]
public class FaceTarget : Component
{
    // empty = face TargetPoint
    public readonly SyncRef<Slot> Target;

    // global point
    public readonly Sync<float3> TargetPoint;

    // up reference for the roll
    public readonly Sync<float3> Up;

    // turn about world up only, never tips
    public readonly Sync<bool> YawOnly;

    // applied after facing, for content whose front isn't local +Z
    public readonly Sync<floatQ> RotationOffset;

    // defaults to this slot's local rotation
    public readonly FieldDrive<floatQ> Rotation;

    public FaceTarget()
    {
        Target = new SyncRef<Slot>(this);
        TargetPoint = new Sync<float3>(this, float3.Zero);
        Up = new Sync<float3>(this, float3.Up);
        YawOnly = new Sync<bool>(this, false);
        RotationOffset = new Sync<floatQ>(this, floatQ.Identity);
        Rotation = new FieldDrive<floatQ>(this) { LocalValueOnly = true };
    }

    public override void OnStart()
    {
        base.OnStart();
        // ShouldApplyDefault not IsLinkValid, a link from the wire or a save already names a field and one saved
        // empty was emptied on purpose. leave both alone
        if (Rotation.ShouldApplyDefault)
            Rotation.DriveTarget(Slot.LocalRotation);
    }

    public override void OnUpdate(float delta)
    {
        if (!Rotation.IsLinkValid)
            return;

        var parent = Slot?.Parent;
        if (parent == null)
            return;

        var target = Target.Target;
        var point = target != null && !target.IsDestroyed ? target.GlobalPosition : TargetPoint.Value;
        if (!UserFacing.TryLookRotation(Slot!.GlobalPosition, point, Up.Value, YawOnly.Value, out var global))
            return;

        Rotation.SetValue(parent.GlobalRotationToLocal(global) * RotationOffset.Value);
    }
}
