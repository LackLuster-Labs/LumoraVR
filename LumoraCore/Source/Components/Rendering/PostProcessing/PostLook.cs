// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

// the world's look at one point once its PostProcessing and zones are laid on, what the renderer gets. a resolve
// reuses one of these, nothing is made per frame - xlinka
public sealed class PostLook
{
    public const int MaxTables = 4;

    // a world at this bloom draws each viewer's own Bloom setting as they set it
    public const float PlainBloomIntensity = 0.5f;

    // where an AutoExposure settles the average light, before Compensation
    public const float ExposureKey = 0.4f;

    // an AutoExposure field left unset
    public const float AdaptMinEV = -1f;
    public const float AdaptMaxEV = 4f;
    public const float AdaptSpeed = 1f;

    public TonemapCurve Tonemap;
    public float Exposure;
    public float WhitePoint;
    public float Brightness;
    public float Contrast;
    public float Saturation;

    // stops on top of Exposure, before the curve
    public float ExposureEV;

    // the grade after the curve, baked into one colour table, see PostLutBaker
    public float AdjustContrast;
    public float AdjustSaturation;
    public float HueShift;
    public float3 ColorFilter;
    public float Temperature;
    public float Tint;
    public float3 Lift;
    public float LiftOffset;
    public float3 Gamma;
    public float GammaOffset;
    public float3 Gain;
    public float GainOffset;
    public float3 MixRed;
    public float3 MixGreen;
    public float3 MixBlue;

    public readonly PostLookTable[] Tables = new PostLookTable[MaxTables];
    public int TableCount;

    public float BloomIntensity;
    public float BloomThreshold;
    public float BloomSoftness;
    public float BloomClamp;
    public PostBloomLevels BloomLevels;
    public float3 BloomTint;
    public TextureAsset? BloomDirt;
    public float BloomDirtIntensity;
    public BloomBlend BloomBlend;

    // how much of an AutoExposure applies, 0 is none. at 0 its range closes on the key and nothing moves, so a zone
    // fades it in without a jump
    public float AutoExposure;
    public float ExposureMinEV;
    public float ExposureMaxEV;
    public float ExposureSpeed;
    public float ExposureCompensation;

    public float OcclusionIntensity;
    public float OcclusionRadius;

    // screen effects drawn over the eye's view, never cameras
    public float VignetteIntensity;
    public float VignetteSmoothness;
    public float VignetteRoundness;
    public bool VignetteRounded;
    public float2 VignetteCenter;
    public float3 VignetteColor;
    public TextureAsset? VignetteMask;
    // how far the Mask's shade has faded in, a zone crossing from the plain shape to a mask goes through both
    public float VignetteMasked;
    public float VignetteOpacity;
    public float GrainIntensity;
    public float GrainSize;
    public bool GrainColored;
    public float Aberration;

    // how much of a DepthOfField applies, 0 is none. a zone fades the blur in with it
    public float DepthOfField;
    public float FocusDistance;
    public float FocusRange;
    public float FocusFalloff;
    public float BlurAmount;
    public bool NearBlur;
    public bool FarBlur;

    public PostLook() => Reset();

    public void Reset()
    {
        Tonemap = TonemapCurve.Linear;
        Exposure = 1f;
        WhitePoint = 1f;
        Brightness = 1f;
        Contrast = 1f;
        Saturation = 1f;
        ExposureEV = 0f;
        AdjustContrast = 1f;
        AdjustSaturation = 1f;
        HueShift = 0f;
        ColorFilter = float3.One;
        Temperature = 0f;
        Tint = 0f;
        Lift = float3.Zero;
        LiftOffset = 0f;
        Gamma = float3.One;
        GammaOffset = 0f;
        Gain = float3.One;
        GainOffset = 0f;
        MixRed = new float3(1f, 0f, 0f);
        MixGreen = new float3(0f, 1f, 0f);
        MixBlue = new float3(0f, 0f, 1f);
        System.Array.Clear(Tables);
        TableCount = 0;
        BloomIntensity = PlainBloomIntensity;
        BloomThreshold = 1f;
        BloomSoftness = 2f;
        BloomClamp = 12f;
        BloomLevels = PostBloomLevels.Plain;
        BloomTint = float3.One;
        BloomDirt = null;
        BloomDirtIntensity = 0f;
        BloomBlend = BloomBlend.Screen;
        AutoExposure = 0f;
        ExposureMinEV = AdaptMinEV;
        ExposureMaxEV = AdaptMaxEV;
        ExposureSpeed = AdaptSpeed;
        ExposureCompensation = 0f;
        OcclusionIntensity = 1f;
        OcclusionRadius = 1f;
        VignetteIntensity = 0f;
        VignetteSmoothness = 0.4f;
        VignetteRoundness = 1f;
        VignetteRounded = false;
        VignetteCenter = new float2(0.5f, 0.5f);
        VignetteColor = float3.Zero;
        VignetteMask = null;
        VignetteMasked = 0f;
        VignetteOpacity = 1f;
        GrainIntensity = 0f;
        GrainSize = 1f;
        GrainColored = false;
        Aberration = 0f;
        DepthOfField = 0f;
        FocusDistance = 10f;
        FocusRange = 0f;
        FocusFalloff = 5f;
        BlurAmount = 0.1f;
        NearBlur = false;
        FarBlur = true;
    }

    public void CopyFrom(PostLook other)
    {
        Tonemap = other.Tonemap;
        Exposure = other.Exposure;
        WhitePoint = other.WhitePoint;
        Brightness = other.Brightness;
        Contrast = other.Contrast;
        Saturation = other.Saturation;
        ExposureEV = other.ExposureEV;
        CopyGrading(other);
        CopyEffects(other);
    }

    public void CopyEffects(PostLook other)
    {
        BloomIntensity = other.BloomIntensity;
        BloomThreshold = other.BloomThreshold;
        BloomSoftness = other.BloomSoftness;
        BloomClamp = other.BloomClamp;
        BloomLevels = other.BloomLevels;
        BloomTint = other.BloomTint;
        BloomDirt = other.BloomDirt;
        BloomDirtIntensity = other.BloomDirtIntensity;
        BloomBlend = other.BloomBlend;
        AutoExposure = other.AutoExposure;
        ExposureMinEV = other.ExposureMinEV;
        ExposureMaxEV = other.ExposureMaxEV;
        ExposureSpeed = other.ExposureSpeed;
        ExposureCompensation = other.ExposureCompensation;
        OcclusionIntensity = other.OcclusionIntensity;
        OcclusionRadius = other.OcclusionRadius;
        VignetteIntensity = other.VignetteIntensity;
        VignetteSmoothness = other.VignetteSmoothness;
        VignetteRoundness = other.VignetteRoundness;
        VignetteRounded = other.VignetteRounded;
        VignetteCenter = other.VignetteCenter;
        VignetteColor = other.VignetteColor;
        VignetteMask = other.VignetteMask;
        VignetteMasked = other.VignetteMasked;
        VignetteOpacity = other.VignetteOpacity;
        GrainIntensity = other.GrainIntensity;
        GrainSize = other.GrainSize;
        GrainColored = other.GrainColored;
        Aberration = other.Aberration;
        DepthOfField = other.DepthOfField;
        FocusDistance = other.FocusDistance;
        FocusRange = other.FocusRange;
        FocusFalloff = other.FocusFalloff;
        BlurAmount = other.BlurAmount;
        NearBlur = other.NearBlur;
        FarBlur = other.FarBlur;
    }

    public void CopyGrading(PostLook other)
    {
        AdjustContrast = other.AdjustContrast;
        AdjustSaturation = other.AdjustSaturation;
        HueShift = other.HueShift;
        ColorFilter = other.ColorFilter;
        Temperature = other.Temperature;
        Tint = other.Tint;
        Lift = other.Lift;
        LiftOffset = other.LiftOffset;
        Gamma = other.Gamma;
        GammaOffset = other.GammaOffset;
        Gain = other.Gain;
        GainOffset = other.GainOffset;
        MixRed = other.MixRed;
        MixGreen = other.MixGreen;
        MixBlue = other.MixBlue;
        System.Array.Copy(other.Tables, Tables, MaxTables);
        TableCount = other.TableCount;
    }

    public bool SameAs(PostLook other)
        => Tonemap == other.Tonemap && Exposure == other.Exposure && WhitePoint == other.WhitePoint
            && Brightness == other.Brightness && Contrast == other.Contrast && Saturation == other.Saturation
            && ExposureEV == other.ExposureEV && SameGrading(other) && SameEffects(other);

    public bool SameEffects(PostLook other)
        => BloomIntensity == other.BloomIntensity && BloomThreshold == other.BloomThreshold
            && BloomSoftness == other.BloomSoftness && BloomClamp == other.BloomClamp && BloomLevels.SameAs(other.BloomLevels)
            && BloomTint == other.BloomTint && ReferenceEquals(BloomDirt, other.BloomDirt)
            && BloomDirtIntensity == other.BloomDirtIntensity && BloomBlend == other.BloomBlend
            && AutoExposure == other.AutoExposure && ExposureMinEV == other.ExposureMinEV && ExposureMaxEV == other.ExposureMaxEV
            && ExposureSpeed == other.ExposureSpeed && ExposureCompensation == other.ExposureCompensation
            && OcclusionIntensity == other.OcclusionIntensity && OcclusionRadius == other.OcclusionRadius
            && VignetteIntensity == other.VignetteIntensity && VignetteSmoothness == other.VignetteSmoothness
            && VignetteRoundness == other.VignetteRoundness && VignetteRounded == other.VignetteRounded
            && VignetteCenter == other.VignetteCenter && VignetteColor == other.VignetteColor
            && ReferenceEquals(VignetteMask, other.VignetteMask) && VignetteMasked == other.VignetteMasked
            && VignetteOpacity == other.VignetteOpacity && GrainIntensity == other.GrainIntensity && GrainSize == other.GrainSize
            && GrainColored == other.GrainColored && Aberration == other.Aberration && DepthOfField == other.DepthOfField
            && FocusDistance == other.FocusDistance && FocusRange == other.FocusRange && FocusFalloff == other.FocusFalloff
            && BlurAmount == other.BlurAmount && NearBlur == other.NearBlur && FarBlur == other.FarBlur;

    // the blur the renderer gets, fading with DepthOfField. far blur starts past the sharp part and is full Falloff
    // later, near blur the same way towards the eye, never reaching behind it
    public bool BlursDepth => DepthBlur > 0f && (NearBlur || FarBlur);

    public float DepthBlur => BlurAmount * DepthOfField;

    public float FarBlurStart => FocusDistance + FocusRange * 0.5f;

    public float NearBlurStart => MathF.Max(0f, FocusDistance - FocusRange * 0.5f);

    public float NearBlurRamp => MathF.Min(FocusFalloff, NearBlurStart);

    // the light an AutoExposure range ends at, see AutoExposure. at AutoExposure 0 both ends sit on the key
    public float AdaptMinLight => AdaptLight(ExposureMinEV);

    public float AdaptMaxLight => AdaptLight(ExposureMaxEV);

    // the average light it settles on, the key moved by Compensation as far as AutoExposure applies
    public float AdaptTarget => ExposureKey * MathF.Pow(2f, ExposureCompensation * AutoExposure);

    // eased in stops, a fade into a dark zone brightens as evenly as one into a bright zone darkens
    private float AdaptLight(float ev)
    {
        float light = 0.125f * MathF.Pow(2f, ev);
        return AutoExposure >= 1f ? light : ExposureKey * MathF.Pow(light / ExposureKey, AutoExposure);
    }

    public bool SameGrading(PostLook other)
    {
        if (AdjustContrast != other.AdjustContrast || AdjustSaturation != other.AdjustSaturation || HueShift != other.HueShift
            || ColorFilter != other.ColorFilter || Temperature != other.Temperature || Tint != other.Tint
            || Lift != other.Lift || LiftOffset != other.LiftOffset || Gamma != other.Gamma || GammaOffset != other.GammaOffset
            || Gain != other.Gain || GainOffset != other.GainOffset
            || MixRed != other.MixRed || MixGreen != other.MixGreen || MixBlue != other.MixBlue || TableCount != other.TableCount)
            return false;
        for (int i = 0; i < TableCount; i++)
        {
            if (!Tables[i].SameAs(other.Tables[i]))
                return false;
        }
        return true;
    }

    // false when the grade after the curve leaves every colour where it was, no table needed
    public bool HasGrading
    {
        get
        {
            if (AdjustContrast != 1f || AdjustSaturation != 1f || HueShift != 0f || ColorFilter != float3.One
                || Temperature != 0f || Tint != 0f || Lift != float3.Zero || LiftOffset != 0f || Gamma != float3.One
                || GammaOffset != 0f || Gain != float3.One || GainOffset != 0f || MixRed != new float3(1f, 0f, 0f)
                || MixGreen != new float3(0f, 1f, 0f) || MixBlue != new float3(0f, 0f, 1f))
                return true;
            for (int i = 0; i < TableCount; i++)
            {
                if (Tables[i].Contribution > 0f)
                    return true;
            }
            return false;
        }
    }

    // the renderer's bounds, a NaN from a drive would black out the whole view
    public void Sanitize()
    {
        Exposure = Finite(Exposure, 1f, 0f, 16f);
        WhitePoint = Finite(WhitePoint, 1f, 0.01f, 64f);
        Brightness = Finite(Brightness, 1f, 0f, 8f);
        Contrast = Finite(Contrast, 1f, 0f, 8f);
        Saturation = Finite(Saturation, 1f, 0f, 8f);
        ExposureEV = Finite(ExposureEV, 0f, -16f, 16f);
        AdjustContrast = Finite(AdjustContrast, 1f, 0f, 8f);
        AdjustSaturation = Finite(AdjustSaturation, 1f, 0f, 8f);
        HueShift = Finite(HueShift, 0f, -360f, 360f);
        ColorFilter = Finite(ColorFilter, float3.One, 0f, 16f);
        Temperature = Finite(Temperature, 0f, -100f, 100f);
        Tint = Finite(Tint, 0f, -100f, 100f);
        Lift = Finite(Lift, float3.Zero, -1f, 1f);
        LiftOffset = Finite(LiftOffset, 0f, -1f, 1f);
        Gamma = Finite(Gamma, float3.One, 0f, 8f);
        GammaOffset = Finite(GammaOffset, 0f, -1f, 1f);
        Gain = Finite(Gain, float3.One, 0f, 8f);
        GainOffset = Finite(GainOffset, 0f, -1f, 1f);
        MixRed = Finite(MixRed, new float3(1f, 0f, 0f), -4f, 4f);
        MixGreen = Finite(MixGreen, new float3(0f, 1f, 0f), -4f, 4f);
        MixBlue = Finite(MixBlue, new float3(0f, 0f, 1f), -4f, 4f);
        for (int i = 0; i < TableCount; i++)
            Tables[i] = Tables[i].WithContribution(Finite(Tables[i].Contribution, 0f, 0f, 1f));
        BloomIntensity = Finite(BloomIntensity, PlainBloomIntensity, 0f, 4f);
        BloomThreshold = Finite(BloomThreshold, 1f, 0f, 16f);
        BloomSoftness = Finite(BloomSoftness, 2f, 0f, 16f);
        BloomClamp = Finite(BloomClamp, 12f, 0f, 256f);
        for (int i = 0; i < PostBloomLevels.Count; i++)
            BloomLevels[i] = Finite(BloomLevels[i], 0f, 0f, 16f);
        BloomTint = Finite(BloomTint, float3.One, 0f, 16f);
        BloomDirtIntensity = Finite(BloomDirtIntensity, 0f, 0f, 10f);
        if (!Enum.IsDefined(BloomBlend))
            BloomBlend = BloomBlend.Screen;
        AutoExposure = Finite(AutoExposure, 0f, 0f, 1f);
        ExposureMinEV = Finite(ExposureMinEV, AdaptMinEV, -8f, 16f);
        ExposureMaxEV = Finite(ExposureMaxEV, AdaptMaxEV, -8f, 16f);
        if (ExposureMaxEV < ExposureMinEV)
            ExposureMaxEV = ExposureMinEV;
        ExposureSpeed = Finite(ExposureSpeed, AdaptSpeed, 0.05f, 10f);
        ExposureCompensation = Finite(ExposureCompensation, 0f, -8f, 8f);
        OcclusionIntensity = Finite(OcclusionIntensity, 1f, 0f, 4f);
        OcclusionRadius = Finite(OcclusionRadius, 1f, 0.05f, 8f);
        VignetteIntensity = Finite(VignetteIntensity, 0f, 0f, 1f);
        VignetteSmoothness = Finite(VignetteSmoothness, 0.4f, 0f, 1f);
        VignetteRoundness = Finite(VignetteRoundness, 1f, 0f, 1f);
        VignetteCenter = float.IsFinite(VignetteCenter.x) && float.IsFinite(VignetteCenter.y)
            ? new float2(System.Math.Clamp(VignetteCenter.x, -1f, 2f), System.Math.Clamp(VignetteCenter.y, -1f, 2f))
            : new float2(0.5f, 0.5f);
        VignetteColor = Finite(VignetteColor, float3.Zero, 0f, 16f);
        VignetteMasked = Finite(VignetteMasked, 0f, 0f, 1f);
        VignetteOpacity = Finite(VignetteOpacity, 1f, 0f, 1f);
        GrainIntensity = Finite(GrainIntensity, 0f, 0f, 1f);
        GrainSize = Finite(GrainSize, 1f, 1f, 8f);
        Aberration = Finite(Aberration, 0f, 0f, 1f);
        DepthOfField = Finite(DepthOfField, 0f, 0f, 1f);
        FocusDistance = Finite(FocusDistance, 10f, 0.01f, 10000f);
        FocusRange = Finite(FocusRange, 0f, 0f, 10000f);
        FocusFalloff = Finite(FocusFalloff, 5f, 0f, 10000f);
        BlurAmount = Finite(BlurAmount, 0.1f, 0f, 1f);
    }

    private static float Finite(float value, float fallback, float min, float max)
        => float.IsFinite(value) ? System.Math.Clamp(value, min, max) : fallback;

    private static float3 Finite(float3 value, float3 fallback, float min, float max)
        => float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z)
            ? new float3(System.Math.Clamp(value.x, min, max), System.Math.Clamp(value.y, min, max), System.Math.Clamp(value.z, min, max))
            : fallback;
}
