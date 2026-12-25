// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Components;

// the world's look at one point once its PostProcessing and zones are laid on, what the renderer gets. a resolve
// reuses one of these, nothing is made per frame - xlinka
public sealed class PostLook
{
    public const int MaxTables = 4;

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
            && ExposureEV == other.ExposureEV && SameGrading(other);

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
    }

    private static float Finite(float value, float fallback, float min, float max)
        => float.IsFinite(value) ? System.Math.Clamp(value, min, max) : fallback;

    private static float3 Finite(float3 value, float3 fallback, float min, float max)
        => float.IsFinite(value.x) && float.IsFinite(value.y) && float.IsFinite(value.z)
            ? new float3(System.Math.Clamp(value.x, min, max), System.Math.Clamp(value.y, min, max), System.Math.Clamp(value.z, min, max))
            : fallback;
}
