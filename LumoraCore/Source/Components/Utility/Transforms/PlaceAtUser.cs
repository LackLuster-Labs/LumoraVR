// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components.Utility;

[ComponentCategory("Utility/Transforms")]
public class PlaceAtUser : Component
{
    public readonly Sync<FacingUserMode> Mode;

    // only used in SpecificUser mode
    public readonly SyncRef<User> User;

    // head instead of the body root
    public readonly Sync<bool> UseHead;

    // node's own space, scaled with the user
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> Offset;

    // applied after the node's rotation
    public readonly Sync<floatQ> RotationOffset;

    public readonly Sync<bool> FollowRotation;

    // defaults to this slot's local position
    public readonly FieldDrive<float3> Position;

    // defaults to this slot's local rotation
    public readonly FieldDrive<floatQ> Rotation;

    private readonly NearestUserTracker _nearest = new();

    public PlaceAtUser()
    {
        Mode = new Sync<FacingUserMode>(this, FacingUserMode.LocalUser);
        User = new SyncRef<User>(this);
        UseHead = new Sync<bool>(this, true);
        Offset = new Sync<float3>(this, float3.Zero);
        RotationOffset = new Sync<floatQ>(this, floatQ.Identity);
        FollowRotation = new Sync<bool>(this, false);
        Position = new FieldDrive<float3>(this) { LocalValueOnly = true };
        Rotation = new FieldDrive<floatQ>(this) { LocalValueOnly = true };
    }

    public override void OnStart()
    {
        base.OnStart();
        // the default is the maker's to set and it replicates from there. a peer starting one with an empty drive wired
        // it again itself, on someone else's thing that got refused and logged - xlinka
        if (!IsMintedHere)
            return;
        if (Position.ShouldApplyDefault)
            Position.DriveTarget(Slot.LocalPosition);
        if (Rotation.ShouldApplyDefault)
            Rotation.DriveTarget(Slot.LocalRotation);
    }

    public override void OnUpdate(float delta)
    {
        var parent = Slot?.Parent;
        if (parent == null)
            return;

        var from = Slot!.GlobalPosition;
        var root = _nearest.Resolve(World, in from, delta, Mode.Value, User.Target);
        if (root == null)
            return;

        var node = UseHead.Value ? root.HeadSlot : root.Slot;
        if (node == null || node.IsDestroyed)
            return;

        var nodeRotation = node.GlobalRotation;
        var target = node.GlobalPosition + nodeRotation * (Offset.Value * root.GlobalScale);
        Position.SetValue(parent.GlobalPointToLocal(target));

        if (FollowRotation.Value)
            Rotation.SetValue(parent.GlobalRotationToLocal(nodeRotation * RotationOffset.Value));
    }
}
