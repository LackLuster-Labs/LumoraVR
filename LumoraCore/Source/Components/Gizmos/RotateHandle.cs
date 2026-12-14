// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components.Gizmos;

[ComponentCategory("Hidden")]
public class RotateHandle : TransformHandle
{
    // local units, matching the torus visual
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Radius;

    // half-width of the hit band around the circle, local units. wider than the 0.004 tube you see, a ring is a thin
    // thing to point at
    private const float PickBand = 0.022f;

    private float3 _axis;
    private float3 _center;
    private float3 _basisU;
    private float3 _basisV;
    private floatQ _startRotation;
    private float _startAngle;
    private bool _valid;

    public RotateHandle()
    {
        Radius = new Sync<float>(this, 0.25f);
    }

    protected override Localization.LocaleText DragDescription => UndoLocale.Rotate;

    protected override bool PosesTarget => true;

    protected override void BeginDrag(Slot target, float3 rayOrigin, float3 rayDirection)
    {
        ReadDragRay(ref rayOrigin, ref rayDirection);
        _axis = DragAxis;
        _center = DragCenter;
        _startRotation = DragRotation(target);

        // plane basis perpendicular to the axis, reference axis picked farthest from parallel
        var reference = MathF.Abs(float3.Dot(_axis, float3.Up)) > 0.9f ? float3.Right : float3.Up;
        _basisU = float3.Cross(_axis, reference).Normalized;
        _basisV = float3.Cross(_axis, _basisU);

        _valid = TryReadAngle(rayOrigin, rayDirection, out _startAngle);
    }

    protected override void UpdateDrag(Slot target, float3 rayOrigin, float3 rayDirection)
    {
        ReadDragRay(ref rayOrigin, ref rayDirection);
        if (!_valid)
            return;
        if (!TryReadAngle(rayOrigin, rayDirection, out float angle))
            return; // beam parallel to the ring plane this frame, hold rotation
        TurnTarget(target, floatQ.AxisAngleRad(_axis, angle - _startAngle) * _startRotation);
    }

    private bool TryReadAngle(float3 rayOrigin, float3 rayDirection, out float angle)
    {
        angle = 0f;
        if (!RayPlane(rayOrigin, rayDirection, _center, _axis, out var hit))
            return false;
        var dir = hit - _center;
        if (dir.LengthSquared < 1e-8f)
            return false;
        angle = MathF.Atan2(float3.Dot(dir, _basisV), float3.Dot(dir, _basisU));
        return true;
    }

    // LASER HIT, ring in local XZ, normal +Y. a beam along the plane misses on purpose
    public override bool TryGetLaserPointerHit(InteractionBeam laser, in float3 rayOrigin, in float3 rayDirection,
        float maxDistance, out LaserPointerHit hit)
    {
        hit = default;
        var slot = Slot;
        if (slot == null || slot.IsDestroyed || slot.IsLocallyHidden || !DevToolItem.CanManipulateGizmos(laser) || !TargetIsEditable)
            return false;

        var normal = (slot.GlobalRotation * float3.Up).Normalized;
        float denom = float3.Dot(rayDirection, normal);
        if (MathF.Abs(denom) < 1e-5f)
            return false;

        var center = slot.GlobalPosition;
        float distance = float3.Dot(center - rayOrigin, normal) / denom;
        if (distance < 0f || distance > maxDistance)
            return false;

        var point = rayOrigin + rayDirection * distance;
        var offset = point - center;
        float radiusAtHit = MathF.Sqrt(offset.LengthSquared);

        // the whole rig is distance-scaled so carry local units to world through the slots scale or the pick band
        // shrinks as the gizmo grows
        var scale = slot.GlobalScale;
        float worldScale = (MathF.Abs(scale.x) + MathF.Abs(scale.y) + MathF.Abs(scale.z)) / 3f;
        if (worldScale <= 0f)
            return false;

        if (MathF.Abs(radiusAtHit - Radius.Value * worldScale) > PickBand * worldScale)
            return false;

        hit = new LaserPointerHit(distance, point);
        return true;
    }
}
