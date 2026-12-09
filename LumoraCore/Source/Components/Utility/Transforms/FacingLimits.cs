// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Utility;

internal static class FacingLimits
{
    private const float DegreesToRadians = MathF.PI / 180f;

    internal static bool Finite(float3 value)
        => float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z)
            && float.IsFinite(value.LengthSquared);

    internal static bool TryLimit(floatQ rotation, float3 swingAxis, float3 twistAxis,
        float maxSwingDegrees, float maxTwistDegrees, out floatQ result)
    {
        result = rotation;
        float length = floatQ.Dot(rotation, rotation);
        if (!float.IsFinite(length) || length < 1e-12f
            || !float.IsFinite(maxSwingDegrees) || !float.IsFinite(maxTwistDegrees))
            return false;
        if (maxSwingDegrees >= 180f && maxTwistDegrees >= 180f)
            return true;
        if (!Finite(swingAxis) || !Finite(twistAxis))
            return false;

        rotation = rotation.Normalized;
        var reference = swingAxis.LengthSquared > 1e-12f ? swingAxis.Normalized : new float3(0f, 0f, 1f);
        var twistReference = twistAxis.LengthSquared > 1e-12f ? twistAxis.Normalized : float3.Right;
        var forward = rotation * reference;
        var axis = float3.Cross(reference, forward);
        float angle = MathF.Atan2(axis.Length, float3.Dot(reference, forward));
        float swingLimit = System.Math.Clamp(maxSwingDegrees, 0f, 180f) * DegreesToRadians;
        if (angle > swingLimit)
        {
            if (axis.LengthSquared < 1e-12f)
                axis = Perpendicular(reference, twistReference);
            // move back along the same arc, carrying the other axes with it - xlinka
            rotation = (floatQ.AxisAngle(axis.Normalized, swingLimit - angle) * rotation).Normalized;
            forward = rotation * reference;
        }

        if (maxTwistDegrees < 180f)
        {
            var neutralUp = Perpendicular(forward, twistReference);
            var turnedUp = Perpendicular(forward, rotation * twistReference);
            float twist = MathF.Atan2(float3.Dot(forward, float3.Cross(neutralUp, turnedUp)),
                System.Math.Clamp(float3.Dot(neutralUp, turnedUp), -1f, 1f));
            float twistLimit = System.Math.Clamp(maxTwistDegrees, 0f, 180f) * DegreesToRadians;
            float limited = System.Math.Clamp(twist, -twistLimit, twistLimit);
            rotation = (floatQ.AxisAngle(forward, limited - twist) * rotation).Normalized;
        }
        result = rotation;
        return float.IsFinite(floatQ.Dot(result, result));
    }

    private static float3 Perpendicular(float3 normal, float3 reference)
    {
        var tangent = reference - normal * float3.Dot(reference, normal);
        if (tangent.LengthSquared < 1e-12f)
        {
            reference = MathF.Abs(normal.y) < 0.9f ? float3.Up : new float3(1f, 0f, 0f);
            tangent = reference - normal * float3.Dot(reference, normal);
        }
        return tangent.Normalized;
    }
}
