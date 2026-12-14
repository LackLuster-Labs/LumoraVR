// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Numerics;
using Lumora.Core.Input;

namespace Lumora.Source.Godot.Input.Drivers;

// Pimax Play's VRChat OSC output uses +Z forward, pitch down and yaw right
internal static class PimaxPlayGaze
{
    internal static bool TryRead(string address, ReadOnlySpan<float> values, out EyeReading eyes)
    {
        eyes = EyeReading.Open;
        foreach (float value in values)
            if (!float.IsFinite(value))
                return false;

        Vector3 left, right;
        switch (address)
        {
            case "/tracking/eye/CenterVec" when values.Length == 3:
            case "/tracking/eye/CenterVecFull" when values.Length == 3:
                left = right = Direction(values);
                if (address == "/tracking/eye/CenterVecFull")
                    eyes.FocusDistance = left.Length();
                break;
            case "/tracking/eye/LeftRightVec" when values.Length == 6:
                left = Direction(values);
                right = Direction(values[3..]);
                break;
            case "/tracking/eye/CenterPitchYaw" when values.Length == 2:
            case "/tracking/eye/CenterPitchYawDist" when values.Length == 3:
                left = right = Angles(values);
                if (values.Length == 3)
                    eyes.FocusDistance = Math.Max(0f, values[2]);
                break;
            case "/tracking/eye/LeftRightPitchYaw" when values.Length == 4:
                left = Angles(values);
                right = Angles(values[2..]);
                break;
            default:
                return false;
        }

        if (!Valid(left) || !Valid(right))
            return false;
        eyes.LeftGaze = Vector3.Normalize(left);
        eyes.RightGaze = Vector3.Normalize(right);
        var sum = eyes.LeftGaze + eyes.RightGaze;
        if (!Valid(sum))
            return false;
        eyes.CombinedGaze = Vector3.Normalize(sum);
        return true;
    }

    private static bool Valid(Vector3 direction) => direction.LengthSquared() is > 1e-12f and < float.PositiveInfinity;
    private static Vector3 Direction(ReadOnlySpan<float> v) => new(v[0], v[1], -v[2]);

    private static Vector3 Angles(ReadOnlySpan<float> v)
    {
        var (sinPitch, cosPitch) = MathF.SinCos(v[0] * (MathF.PI / 180f));
        var (sinYaw, cosYaw) = MathF.SinCos(v[1] * (MathF.PI / 180f));
        return new Vector3(cosPitch * sinYaw, -sinPitch, -cosPitch * cosYaw);
    }
}
