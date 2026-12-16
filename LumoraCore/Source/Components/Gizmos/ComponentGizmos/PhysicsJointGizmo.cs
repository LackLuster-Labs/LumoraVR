// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Gizmos;

// the other end moves on its own, so look again when either end has moved
[ComponentCategory("Utility/Gizmos")]
[GizmoForComponent(typeof(PhysicsJoint))]
public class PhysicsJointGizmo : ComponentGizmo
{
    private readonly GizmoWireBuilder _drawn = new();
    private float3 _otherAt = new(float.NaN, 0f, 0f);
    private floatQ _otherTurn = new(float.NaN, 0f, 0f, 1f);
    private float3 _mineAt = new(float.NaN, 0f, 0f);
    private floatQ _mineTurn = new(float.NaN, 0f, 0f, 1f);

    protected override color BaseTint => JointSketch.Tint;

    // built in world space and converted back through the rigs pose, a scaled target would skew it otherwise
    protected override bool ShapeUsesTargetScale => false;

    protected override void CollectShapeFields(List<IChangeable> fields)
    {
        if (TargetAs<PhysicsJoint>() is not { } joint)
            return;
        fields.Add(joint.ConnectedBody);
        fields.Add(joint.ConnectedCharacter);
        fields.Add(joint.Anchor);
        fields.Add(joint.Axis);
        fields.Add(joint.ConnectedAnchor);
        fields.Add(joint.ConnectedRotation);
    }

    protected override void BuildWire(GizmoWireBuilder wire)
    {
        if (TargetAs<PhysicsJoint>() is not { Slot: { IsDestroyed: false } slot } joint)
            return;
        _drawn.Clear();
        JointSketch.Of(joint).Draw(_drawn);
        var back = slot.GlobalRotation.Inverse;
        var at = slot.GlobalPosition;
        for (int i = 0; i + 1 < _drawn.Count; i += 2)
        {
            wire.Tint = _drawn.Colors[i];
            wire.Line(back * (_drawn.Vertices[i] - at), back * (_drawn.Vertices[i + 1] - at));
        }
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (!IsVisible || TargetAs<PhysicsJoint>() is not { Slot: { IsDestroyed: false } slot } joint)
            return;
        var other = joint.OtherSlot;
        var otherAt = other?.GlobalPosition ?? float3.Zero;
        var otherTurn = other?.GlobalRotation ?? floatQ.Identity;
        var mineAt = slot.GlobalPosition;
        var mineTurn = slot.GlobalRotation;
        if (Near(otherAt, _otherAt) && Near(mineAt, _mineAt) && Near(otherTurn, _otherTurn) && Near(mineTurn, _mineTurn))
            return;
        _otherAt = otherAt;
        _otherTurn = otherTurn;
        _mineAt = mineAt;
        _mineTurn = mineTurn;
        MarkShapeDirty();
    }

    private static bool Near(in float3 a, in float3 b) => float3.DistanceSquared(a, b) < 1e-8f;

    private static bool Near(in floatQ a, in floatQ b) => System.MathF.Abs(floatQ.Dot(a, b)) > 0.9999999f;
}
