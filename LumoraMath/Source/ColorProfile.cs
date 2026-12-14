// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Math;

// colors arent tagged with a profile so convert at the boundary with ToLinear()/ToGamma(). lighting, blending and
// interpolation are only right in linear -xlinka
public enum ColorProfile
{
    Linear,
    sRGB,
}

// sRGB per IEC 61966-2-1, per component, alpha never gamma-encoded. linear segment covers <= 0, power segment extrapolates past 1.0 so HDR converts sanely -xlinka
public static class ColorSpace
{
    public static float GammaToLinear(float c)
        => c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);

    public static float LinearToGamma(float c)
        => c <= 0.0031308f ? c * 12.92f : 1.055f * MathF.Pow(c, 1f / 2.4f) - 0.055f;
}
