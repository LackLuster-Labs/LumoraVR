// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Gizmos;

// cone and arrow open along local -Z, the light nodes emit direction, so float3.Backward here not bloody Forward
// spot-angle pad, degrees through a rim radius is a tangent so units-per-degree re-linearises every layout -xlinka
[ComponentCategory("Utility/Gizmos")]
[GizmoForComponent(typeof(Light))]
public class LightGizmo : ComponentGizmo
{
    private ExtentHandle? _range;
    private ExtentHandle? _spotAngle;

    // warm yellow, reads apart from the green colliders
    protected override color BaseTint => new(1f, 0.92f, 0.35f, 0.85f);

    protected override void CollectShapeFields(List<IChangeable> fields)
    {
        if (TargetAs<Light>() is not { } light)
            return;
        fields.Add(light.Type);
        fields.Add(light.Range);
        fields.Add(light.SpotAngle);
        fields.Add(light.RotationOffset);
        fields.Add(light.CookieShape);
        fields.Add(light.CookieAspect);
    }

    // the lights own turn from its slot, see Light.RotationOffset. shapes and pads follow it
    private static floatQ Turn(Light light)
    {
        var q = light.RotationOffset.Value;
        return q.x == 0f && q.y == 0f && q.z == 0f && q.w == 0f ? floatQ.Identity : q.Normalized;
    }

    protected override void BuildWire(GizmoWireBuilder wire)
    {
        if (TargetAs<Light>() is not { } light)
            return;

        float range = MathF.Max(light.Range.Value, 0f);
        switch (light.Type.Value)
        {
            case LightType.Point:
                wire.Sphere(float3.Zero, range);
                break;

            case LightType.Spot:
                {
                    float wide = MathF.Tan(HalfAngle(light.SpotAngle.Value));
                    var turn = Turn(light);
                    if (light.CookieShape.Value == LightCookieShape.Rectangle)
                    {
                        var frame = light.CookieFrame;
                        float tall = 2f * MathF.Atan(wide * frame.y) / DegreesToRadians;
                        wire.Frustum(float3.Zero, turn * float3.Backward, turn * float3.Up, turn * float3.Right, tall, frame.x / frame.y, 0f, range);
                        break;
                    }
                    wire.Cone(float3.Zero, turn * float3.Backward, range * wide, range, segments: 32, ribs: 4);
                    break;
                }

            default:
                // directional light has no reach just a direction. fixed length cos its a pointer, scaling it would
                // imply a falloff that doesnt exist
                wire.Arrow(float3.Zero, Turn(light) * float3.Backward, DirectionalLength, DirectionalLength * 0.2f);
                break;
        }
    }

    protected override void BuildHandles()
    {
        if (TargetAs<Light>() is not { } light)
            return;

        _range = AddHandle("Range", float3.Right, light.Range, 1f, GizmoMaterialKind.Center, MinimumRange);
        _range.ValueName.Value = "Range";

        _spotAngle = AddHandle("SpotAngle", float3.Right, light.SpotAngle, 1f, GizmoMaterialKind.AxisX,
            MinimumAngle, MaximumAngle);
        _spotAngle.ValueName.Value = "Spot Angle";
    }

    protected override void LayoutHandles()
    {
        if (TargetAs<Light>() is not { } light)
            return;

        float range = MathF.Max(light.Range.Value, 0f);
        switch (light.Type.Value)
        {
            case LightType.Point:
                // sideways so the pad isn't swallowed by whatever the light is mounted on
                _range!.LocalAxis.Value = float3.Right;
                _range.DistancePerUnit.Value = 1f;
                PlaceHandle(_range, new float3(range, 0f, 0f));
                HideHandle(_spotAngle);
                break;

            case LightType.Spot:
                {
                    var turn = Turn(light);
                    _range!.LocalAxis.Value = turn * float3.Backward;
                    _range.DistancePerUnit.Value = 1f;
                    PlaceHandle(_range, turn * (float3.Backward * range));

                    float radians = HalfAngle(light.SpotAngle.Value);
                    float radius = range * MathF.Tan(radians);

                    // d(radius)/d(degrees) at the current angle. recomputed every layout cos the tangents slope is
                    // nowhere near constant across the range
                    float cos = MathF.Cos(radians);
                    float perDegree = range * 0.5f * DegreesToRadians / MathF.Max(cos * cos, 1e-4f);
                    _spotAngle!.LocalAxis.Value = turn * float3.Right;
                    _spotAngle.DistancePerUnit.Value = perDegree;
                    PlaceHandle(_spotAngle, turn * (new float3(radius, 0f, 0f) + float3.Backward * range));
                    break;
                }

            default:
                HideHandle(_range);
                HideHandle(_spotAngle);
                break;
        }
    }

    // SpotAngle is the full cone angle so the rim is half of it from the axis. with the full angle the cone draws
    // three times as wide as the light - xlinka
    private static float HalfAngle(float degrees) => System.Math.Clamp(degrees, MinimumAngle, MaximumAngle) * 0.5f * DegreesToRadians;

    private const float DegreesToRadians = MathF.PI / 180f;
    private const float DirectionalLength = 0.5f;
    private const float MinimumRange = 0.01f;

    // zero cone draws nothing and a half turn is a plane, the spot light refuses both
    private const float MinimumAngle = 1f;
    private const float MaximumAngle = 179f;
}
