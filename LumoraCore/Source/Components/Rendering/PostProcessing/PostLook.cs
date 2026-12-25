// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components;

// the world's look at one point once its PostProcessing and zones are laid on, what the renderer gets. a resolve
// reuses one of these, nothing is made per frame - xlinka
public sealed class PostLook
{
    public TonemapCurve Tonemap;
    public float Exposure;
    public float WhitePoint;
    public float Brightness;
    public float Contrast;
    public float Saturation;

    public PostLook() => Reset();

    public void Reset()
    {
        Tonemap = TonemapCurve.Linear;
        Exposure = 1f;
        WhitePoint = 1f;
        Brightness = 1f;
        Contrast = 1f;
        Saturation = 1f;
    }

    public void CopyFrom(PostLook other)
    {
        Tonemap = other.Tonemap;
        Exposure = other.Exposure;
        WhitePoint = other.WhitePoint;
        Brightness = other.Brightness;
        Contrast = other.Contrast;
        Saturation = other.Saturation;
    }

    public bool SameAs(PostLook other)
        => Tonemap == other.Tonemap && Exposure == other.Exposure && WhitePoint == other.WhitePoint
            && Brightness == other.Brightness && Contrast == other.Contrast && Saturation == other.Saturation;

    // the renderer's bounds, a NaN from a drive would black out the whole view
    public void Sanitize()
    {
        Exposure = Finite(Exposure, 1f, 0f, 16f);
        WhitePoint = Finite(WhitePoint, 1f, 0.01f, 64f);
        Brightness = Finite(Brightness, 1f, 0f, 8f);
        Contrast = Finite(Contrast, 1f, 0f, 8f);
        Saturation = Finite(Saturation, 1f, 0f, 8f);
    }

    private static float Finite(float value, float fallback, float min, float max)
        => float.IsFinite(value) ? System.Math.Clamp(value, min, max) : fallback;
}
