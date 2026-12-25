// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;
using Lumora.Core.Math;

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

    public float? ExposureEV;
    public float? AdjustContrast;
    public float? AdjustSaturation;
    public float? HueShift;
    public float3? ColorFilter;
    public float? Temperature;
    public float? Tint;
    public float3? Lift;
    public float? LiftOffset;
    public float3? Gamma;
    public float? GammaOffset;
    public float3? Gain;
    public float? GainOffset;
    public float3? MixRed;
    public float3? MixGreen;
    public float3? MixBlue;
    public PostLookTable? Table;

    public float? BloomIntensity;
    public float? BloomThreshold;
    public float? BloomSoftness;
    public float? BloomSpread;
    public float? BloomClamp;
    public float3? BloomTint;
    public TextureAsset? BloomDirt;
    public float? BloomDirtIntensity;
    public BloomBlend? BloomBlend;

    // 1 while an AutoExposure is on the anchor
    public float? AutoExposure;
    public float? ExposureMinEV;
    public float? ExposureMaxEV;
    public float? ExposureSpeed;
    public float? ExposureCompensation;

    public float? OcclusionIntensity;
    public float? OcclusionRadius;

    public float? VignetteIntensity;
    public float? VignetteSmoothness;
    public float? VignetteRoundness;
    public bool? VignetteRounded;
    public float2? VignetteCenter;
    public float3? VignetteColor;
    public TextureAsset? VignetteMask;
    // 1 while a Vignette with a Mask is on the anchor
    public float? VignetteMasked;
    public float? VignetteOpacity;

    public float? GrainIntensity;
    public float? GrainSize;
    public bool? GrainColored;

    public float? Aberration;

    // 1 while a DepthOfField is on the anchor
    public float? DepthOfField;
    public float? FocusDistance;
    public float? FocusRange;
    public float? FocusFalloff;
    public float? BlurAmount;
    public bool? NearBlur;
    public bool? FarBlur;

    public bool IsEmpty => Tonemap == null && Exposure == null && WhitePoint == null && Brightness == null
        && Contrast == null && Saturation == null && ExposureEV == null && AdjustContrast == null && AdjustSaturation == null
        && HueShift == null && ColorFilter == null && Temperature == null && Tint == null && Lift == null && LiftOffset == null
        && Gamma == null && GammaOffset == null && Gain == null && GainOffset == null && MixRed == null && MixGreen == null
        && MixBlue == null && Table == null && BloomIntensity == null && BloomThreshold == null && BloomSoftness == null
        && BloomSpread == null && BloomClamp == null && BloomTint == null && BloomDirt == null && BloomDirtIntensity == null
        && BloomBlend == null && AutoExposure == null && ExposureMinEV == null && ExposureMaxEV == null && ExposureSpeed == null
        && ExposureCompensation == null && OcclusionIntensity == null && OcclusionRadius == null && VignetteIntensity == null
        && VignetteSmoothness == null && VignetteRoundness == null && VignetteRounded == null && VignetteCenter == null
        && VignetteColor == null && VignetteMask == null && VignetteMasked == null && VignetteOpacity == null
        && GrainIntensity == null && GrainSize == null && GrainColored == null && Aberration == null && DepthOfField == null
        && FocusDistance == null && FocusRange == null && FocusFalloff == null && BlurAmount == null && NearBlur == null
        && FarBlur == null;

    public void Clear()
    {
        Tonemap = null;
        Exposure = null;
        WhitePoint = null;
        Brightness = null;
        Contrast = null;
        Saturation = null;
        ExposureEV = null;
        AdjustContrast = null;
        AdjustSaturation = null;
        HueShift = null;
        ColorFilter = null;
        Temperature = null;
        Tint = null;
        Lift = null;
        LiftOffset = null;
        Gamma = null;
        GammaOffset = null;
        Gain = null;
        GainOffset = null;
        MixRed = null;
        MixGreen = null;
        MixBlue = null;
        Table = null;
        BloomIntensity = null;
        BloomThreshold = null;
        BloomSoftness = null;
        BloomSpread = null;
        BloomClamp = null;
        BloomTint = null;
        BloomDirt = null;
        BloomDirtIntensity = null;
        BloomBlend = null;
        AutoExposure = null;
        ExposureMinEV = null;
        ExposureMaxEV = null;
        ExposureSpeed = null;
        ExposureCompensation = null;
        OcclusionIntensity = null;
        OcclusionRadius = null;
        VignetteIntensity = null;
        VignetteSmoothness = null;
        VignetteRoundness = null;
        VignetteRounded = null;
        VignetteCenter = null;
        VignetteColor = null;
        VignetteMask = null;
        VignetteMasked = null;
        VignetteOpacity = null;
        GrainIntensity = null;
        GrainSize = null;
        GrainColored = null;
        Aberration = null;
        DepthOfField = null;
        FocusDistance = null;
        FocusRange = null;
        FocusFalloff = null;
        BlurAmount = null;
        NearBlur = null;
        FarBlur = null;
    }
}
