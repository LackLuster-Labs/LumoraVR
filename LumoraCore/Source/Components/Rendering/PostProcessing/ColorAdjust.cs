// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Components;

// exposure before the curve, and contrast, saturation, hue and a colour filter after it, baked into the look's colour
// table. these sit on top of the PostProcessing ones, which the renderer does itself - xlinka
[ComponentCategory("Rendering/Post Processing")]
public class ColorAdjust : PostLookEffect
{
    // stops of light, 0 leaves it
    [Range(-8f, 8f, "0.00")]
    public readonly Sync<float?> PostExposure;

    // about middle grey in stops, 1 leaves it
    [Range(0f, 2f, "0.00")]
    public readonly Sync<float?> Contrast;

    // 0 is greyscale, 1 leaves it
    [Range(0f, 2f, "0.00")]
    public readonly Sync<float?> Saturation;

    // degrees round the colour wheel
    [Range(-180f, 180f, "0")]
    public readonly Sync<float?> HueShift;

    // multiplies the light, white leaves it
    public readonly Sync<colorHDR?> ColorFilter;

    public ColorAdjust()
    {
        PostExposure = new Sync<float?>(this, null);
        Contrast = new Sync<float?>(this, null);
        Saturation = new Sync<float?>(this, null);
        HueShift = new Sync<float?>(this, null);
        ColorFilter = new Sync<colorHDR?>(this, null);
    }

    public override void Contribute(PostLookLayer layer)
    {
        if (PostExposure.Value is { } exposure)
            layer.ExposureEV = exposure;
        if (Contrast.Value is { } contrast)
            layer.AdjustContrast = contrast;
        if (Saturation.Value is { } saturation)
            layer.AdjustSaturation = saturation;
        if (HueShift.Value is { } hue)
            layer.HueShift = hue;
        if (ColorFilter.Value is { } filter)
            layer.ColorFilter = new float3(filter.r, filter.g, filter.b);
    }
}
