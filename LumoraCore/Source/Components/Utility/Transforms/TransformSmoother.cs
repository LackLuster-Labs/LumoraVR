// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components.Utility;

// positive update order, the followed slot has to move first or this lags a frame on top of the damping -xlinka
[ComponentCategory("Utility/Transforms")]
[DefaultUpdateOrder(100)]
public class TransformSmoother : Component
{
    public readonly SyncRef<Slot> Source;

    // source's own space
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> Offset;

    // applied after the source's rotation
    public readonly Sync<floatQ> RotationOffset;

    // 0 pins the follower where it is
    public readonly Sync<float> PositionSpeed;

    // 0 pins the follower where it is
    public readonly Sync<float> RotationSpeed;

    // 0 pins the follower where it is
    public readonly Sync<float> ScaleSpeed;

    public readonly Sync<bool> FollowPosition;

    public readonly Sync<bool> FollowRotation;

    public readonly Sync<bool> FollowScale;

    // defaults to this slot's local position
    public readonly FieldDrive<float3> Position;

    // defaults to this slot's local rotation
    public readonly FieldDrive<floatQ> Rotation;

    // defaults to this slot's local scale
    public readonly FieldDrive<float3> Scale;

    public TransformSmoother()
    {
        Source = new SyncRef<Slot>(this);
        Offset = new Sync<float3>(this, float3.Zero);
        RotationOffset = new Sync<floatQ>(this, floatQ.Identity);
        PositionSpeed = new Sync<float>(this, 8f);
        RotationSpeed = new Sync<float>(this, 8f);
        ScaleSpeed = new Sync<float>(this, 8f);
        FollowPosition = new Sync<bool>(this, true);
        FollowRotation = new Sync<bool>(this, true);
        FollowScale = new Sync<bool>(this, false);
        Position = new FieldDrive<float3>(this) { LocalValueOnly = true };
        Rotation = new FieldDrive<floatQ>(this) { LocalValueOnly = true };
        Scale = new FieldDrive<float3>(this) { LocalValueOnly = true };
    }

    public override void OnStart()
    {
        base.OnStart();
        // the maker wires the defaults and they replicate, see PlaceAtUser - xlinka
        if (!IsMintedHere)
            return;
        if (Position.ShouldApplyDefault)
            Position.DriveTarget(Slot.LocalPosition);
        if (Rotation.ShouldApplyDefault)
            Rotation.DriveTarget(Slot.LocalRotation);
        if (Scale.ShouldApplyDefault)
            Scale.DriveTarget(Slot.LocalScale);
    }

    public override void OnUpdate(float delta)
    {
        var source = Source.Target;
        var parent = Slot?.Parent;
        if (source == null || source.IsDestroyed || parent == null || delta <= 0f)
        {
            _trailing = false;
            return;
        }

        if (ReferenceEquals(source, parent))
        {
            Trail(parent, delta);
            return;
        }
        _trailing = false;

        var sourceRotation = source.GlobalRotation;

        if (FollowPosition.Value && Position.IsLinkValid)
        {
            var goal = parent.GlobalPointToLocal(source.GlobalPosition + sourceRotation * Offset.Value);
            Position.SetValue(float3.Lerp(Position.DrivenValue, goal, Factor(PositionSpeed.Value, delta)));
        }

        if (FollowRotation.Value && Rotation.IsLinkValid)
        {
            var goal = parent.GlobalRotationToLocal(sourceRotation * RotationOffset.Value);
            Rotation.SetValue(floatQ.Slerp(Rotation.DrivenValue, goal, Factor(RotationSpeed.Value, delta)));
        }

        if (FollowScale.Value && Scale.IsLinkValid)
        {
            var goal = parent.GlobalScaleToLocal(source.GlobalScale);
            Scale.SetValue(float3.Lerp(Scale.DrivenValue, goal, Factor(ScaleSpeed.Value, delta)));
        }
    }

    // a follower parented to its own source moves with it, its goal never moves and nothing would ever ease
    // that one keeps where it was in the world and eases to the offset in its parent from there - xlinka
    private bool _trailing;
    private float3 _trailPosition;
    private floatQ _trailRotation;
    private float3 _trailScale;

    private void Trail(Slot parent, float delta)
    {
        if (!_trailing)
        {
            _trailPosition = Slot.GlobalPosition;
            _trailRotation = Slot.GlobalRotation;
            _trailScale = Slot.GlobalScale;
            _trailing = true;
        }

        if (FollowPosition.Value && Position.IsLinkValid)
        {
            _trailPosition = float3.Lerp(_trailPosition, parent.LocalPointToGlobal(Offset.Value), Factor(PositionSpeed.Value, delta));
            Position.SetValue(parent.GlobalPointToLocal(_trailPosition));
        }

        if (FollowRotation.Value && Rotation.IsLinkValid)
        {
            _trailRotation = floatQ.Slerp(_trailRotation, parent.GlobalRotation * RotationOffset.Value, Factor(RotationSpeed.Value, delta));
            Rotation.SetValue(parent.GlobalRotationToLocal(_trailRotation));
        }

        if (FollowScale.Value && Scale.IsLinkValid)
        {
            _trailScale = float3.Lerp(_trailScale, parent.GlobalScale, Factor(ScaleSpeed.Value, delta));
            Scale.SetValue(parent.GlobalScaleToLocal(_trailScale));
        }
    }

    private static float Factor(float speed, float delta)
        => speed <= 0f ? 0f : 1f - MathF.Exp(-speed * delta);
}
