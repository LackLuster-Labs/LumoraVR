// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components;

// what one PostProcessing or zone sets on the look, null leaves the value under it alone. filled when its components
// change, only read per frame
public sealed class PostLookLayer
{
    public TonemapCurve? Tonemap;
    public float? Exposure;
    public float? WhitePoint;
    public float? Brightness;
    public float? Contrast;
    public float? Saturation;

    public bool IsEmpty => Tonemap == null && Exposure == null && WhitePoint == null && Brightness == null
        && Contrast == null && Saturation == null;

    public void Clear()
    {
        Tonemap = null;
        Exposure = null;
        WhitePoint = null;
        Brightness = null;
        Contrast = null;
        Saturation = null;
    }
}
