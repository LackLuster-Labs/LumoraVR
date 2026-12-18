// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Components.Utility;

[ComponentCategory("Utility/Transforms")]
public class FaceUser : Component
{
    public readonly Sync<FacingUserMode> Mode;

    // only used in SpecificUser mode
    public readonly SyncRef<User> User;

    // head instead of the body root
    public readonly Sync<bool> FaceHead;

    // turn about world up only, never tips
    public readonly Sync<bool> YawOnly;

    // up reference for the roll
    public readonly Sync<float3> Up;

    // applied after facing, for content whose front isn't local +Z
    public readonly Sync<floatQ> RotationOffset;

    // defaults to this slot's local rotation
    public readonly FieldDrive<floatQ> Rotation;

    private readonly NearestUserTracker _nearest = new();

    public FaceUser()
    {
        Mode = new Sync<FacingUserMode>(this, FacingUserMode.LocalUser);
        User = new SyncRef<User>(this);
        FaceHead = new Sync<bool>(this, true);
        YawOnly = new Sync<bool>(this, true);
        Up = new Sync<float3>(this, float3.Up);
        RotationOffset = new Sync<floatQ>(this, floatQ.Identity);
        Rotation = new FieldDrive<floatQ>(this) { LocalValueOnly = true };
    }

    public override void OnStart()
    {
        base.OnStart();
        // the maker wires the default and it replicates, see PlaceAtUser - xlinka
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

        var from = Slot!.GlobalPosition;
        var root = _nearest.Resolve(World, in from, delta, Mode.Value, User.Target);
        if (root == null)
            return;

        var node = FaceHead.Value ? root.HeadSlot : root.Slot;
        if (node == null || node.IsDestroyed)
            return;

        if (!UserFacing.TryLookRotation(from, node.GlobalPosition, Up.Value, YawOnly.Value, out var global))
            return;

        Rotation.SetValue(parent.GlobalRotationToLocal(global) * RotationOffset.Value);
    }
}
