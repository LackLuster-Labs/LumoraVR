// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Physics;

// quantize each build-scale axis to a signed power of two and leave residual stretch on the shape transform
// reuse the held scale while the requested ratio stays within 0.5..2
// near-zero and nonfinite axes keep their requested value instead of quantizing - xlinka
public static class ShapeBuildScale
{
    private const float Smallest = 1e-4f;

    // held is what this collider built at last, zero for nothing yet
    public static float3 Of(float3 scale, float3 held)
        => new(Axis(scale.x, held.x), Axis(scale.y, held.y), Axis(scale.z, held.z));

    // what the shape's transform has to scale a shape built at built by to land on scale
    public static float3 Stretch(float3 scale, float3 built)
        => new(StretchAxis(scale.x, built.x), StretchAxis(scale.y, built.y), StretchAxis(scale.z, built.z));

    private static float Axis(float wanted, float held)
    {
        float size = System.MathF.Abs(wanted);
        if (!float.IsFinite(wanted) || size < Smallest)
            return wanted;
        if (System.MathF.Abs(held) >= Smallest && float.IsFinite(held))
        {
            float ratio = wanted / held;
            if (ratio >= 0.5f && ratio <= 2f)
                return held;
        }
        int power = System.Math.Clamp((int)System.MathF.Round(System.MathF.Log2(size)), -126, 127);
        return System.MathF.CopySign(System.MathF.ScaleB(1f, power), wanted);
    }

    // a shape still waiting on a build for a scale it can't stretch to keeps its old size meanwhile, like before
    private static float StretchAxis(float wanted, float built)
    {
        if (wanted == built || !(System.MathF.Abs(built) >= Smallest))
            return 1f;
        float ratio = wanted / built;
        return float.IsFinite(ratio) && ratio >= 1e-3f ? ratio : 1f;
    }
}
