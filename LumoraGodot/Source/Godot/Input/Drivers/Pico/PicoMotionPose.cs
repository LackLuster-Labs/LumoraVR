// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Source.Godot.Input.Drivers;

internal static class PicoMotionPose
{
    internal static bool TryNormalize(float3 position, floatQ orientation, out floatQ normalized)
    {
        normalized = floatQ.Identity;
        if (!float.IsFinite(position.x) || !float.IsFinite(position.y) || !float.IsFinite(position.z)
            || !float.IsFinite(orientation.x) || !float.IsFinite(orientation.y)
            || !float.IsFinite(orientation.z) || !float.IsFinite(orientation.w))
            return false;
        float lengthSquared = orientation.x * orientation.x + orientation.y * orientation.y
            + orientation.z * orientation.z + orientation.w * orientation.w;
        if (!float.IsFinite(lengthSquared) || lengthSquared < 0.5f || lengthSquared > 1.5f)
            return false;
        float scale = 1f / MathF.Sqrt(lengthSquared);
        normalized = new floatQ(orientation.x * scale, orientation.y * scale, orientation.z * scale, orientation.w * scale);
        return true;
    }
}
