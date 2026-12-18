// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Components.Utility;

[ComponentCategory("Utility/Transforms")]
public class FaceTarget : Component
{
    // empty = face TargetPoint
    public readonly SyncRef<Slot> Target;

    // used when Target is empty, in TargetSpace
    public readonly Sync<float3> TargetPoint;

    public readonly PointSpace TargetSpace;

    // up reference for the roll
    public readonly Sync<float3> Up;

    // turn about world up only, never tips
    public readonly Sync<bool> YawOnly;

    // applied after facing, for content whose front isn't local +Z
    public readonly Sync<floatQ> RotationOffset;

    public readonly Sync<float3> SwingAxis;
    public readonly Sync<float3> TwistAxis;
    public readonly Sync<float> MaxSwingDegrees;
    public readonly Sync<float> MaxTwistDegrees;

    // defaults to this slot's local rotation
    public readonly FieldDrive<floatQ> Rotation;

    public FaceTarget()
    {
        Target = new SyncRef<Slot>(this);
        TargetPoint = new Sync<float3>(this, float3.Zero);
        TargetSpace = new PointSpace();
        Up = new Sync<float3>(this, float3.Up);
        YawOnly = new Sync<bool>(this, false);
        RotationOffset = new Sync<floatQ>(this, floatQ.Identity);
        SwingAxis = new Sync<float3>(this, new float3(0f, 0f, 1f));
        TwistAxis = new Sync<float3>(this, float3.Right);
        MaxSwingDegrees = new Sync<float>(this, 180f);
        MaxTwistDegrees = new Sync<float>(this, 180f);
        Rotation = new FieldDrive<floatQ>(this) { LocalValueOnly = true };
    }

    public override void OnStart()
    {
        base.OnStart();
        // ShouldApplyDefault not IsLinkValid, a link from the wire or a save already names a field and one saved
        // empty was emptied on purpose. leave both alone. only the maker wires it, see PlaceAtUser - xlinka
        if (IsMintedHere && Rotation.ShouldApplyDefault)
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
        var point = target != null && !target.IsDestroyed ? target.GlobalPosition : TargetSpace.ToGlobal(TargetPoint.Value);
        var from = Slot!.GlobalPosition;
        if (!FacingLimits.Finite(from) || !FacingLimits.Finite(point) || !FacingLimits.Finite(point - from)
            || !FacingLimits.Finite(Up.Value)
            || !UserFacing.TryLookRotation(from, point, Up.Value, YawOnly.Value, out var global))
            return;

        var local = parent.GlobalRotationToLocal(global) * RotationOffset.Value;
        if (FacingLimits.TryLimit(local, SwingAxis.Value, TwistAxis.Value,
            MaxSwingDegrees.Value, MaxTwistDegrees.Value, out var limited))
            Rotation.SetValue(limited);
    }
}
