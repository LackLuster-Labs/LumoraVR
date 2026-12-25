// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Core.Assets.Interop.Unity;

// a profile's colour grading settled over its volumes and baked into exposure, a curve and one table.
// low range grades display encoded colour start to finish, so its table is exact: the picture strip first at its
// contribution, then brightness, contrast about 0.5^2.2, white balance, filter, mixer, lift/gamma/gain, hue,
// saturation, clamped. full range grading happens before the curve in log space and this table applies after the
// curve, so it comes out close, not exact. a volume profile looks its picture strip up last, after the curve, so that
// part is exact -xlinka
internal static class UnityPostGrade
{
    public const int TableSize = 32;

    private const float LowMidGrey = 0.21763764f;
    private const float FullMidGrey = 0.18f;
    private const float HsvEpsilon = 1e-4f;

    // values as the profile states them, percent and all, conversions happen in Prepare
    public sealed class Settings
    {
        public bool Enabled;
        public int Mode = 1;
        public int Tonemapper;
        public float ToeStrength, ToeLength = 0.5f, ShoulderStrength, ShoulderLength = 0.5f, ShoulderAngle, CurveGamma = 1f;
        public string? LowTable;
        public float LowContribution = 1f;
        public string? ExternalTable;
        public float Temperature, Tint;
        public float4 Filter = new(1f, 1f, 1f, 1f);
        public float HueShift, Saturation, Brightness, PostExposure, Contrast;
        public float3 MixRed = new(100f, 0f, 0f), MixGreen = new(0f, 100f, 0f), MixBlue = new(0f, 0f, 100f);
        public float4 Lift = new(1f, 1f, 1f, 0f), Gamma = new(1f, 1f, 1f, 0f), Gain = new(1f, 1f, 1f, 0f);
        public bool VolumeProfile;
        public readonly List<string> Unread = new();
    }

    private readonly record struct Prepared(float Brightness, float Contrast, float3 Balance, float3 Filter, float3 MixRed,
        float3 MixGreen, float3 MixBlue, float3 Lift, float3 InverseGamma, float3 Gain, float Hue, float Saturation);

    private static readonly HashSet<string> GradingEffects = new(StringComparer.Ordinal)
    {
        "ColorGrading", "ColorAdjustments", "WhiteBalance", "ChannelMixer", "LiftGammaGain", "ColorLookup", "Tonemapping",
        "ShadowsMidtonesHighlights", "SplitToning", "ColorCurves",
    };

    public static bool IsGrading(string effect) => GradingEffects.Contains(effect);

    // layers in the order they apply, lowest priority first. each switched-on effect moves the values it overrides
    // toward its own by its weight, numbers by lerp, choices and tables once the weight is past 0
    public static Settings Settle(IEnumerable<(UnityPostEffect Effect, float Weight, bool VolumeProfile)> layers)
    {
        var s = new Settings();
        foreach (var (effect, weight, volumeProfile) in layers)
        {
            if (!effect.Active || !IsGrading(effect.Name) || !(weight > 0f))
                continue;
            float w = MathF.Min(weight, 1f);
            if (volumeProfile)
            {
                s.VolumeProfile = true;
                s.Enabled = true;
            }
            foreach (var p in effect.Overridden)
                Apply(s, effect.Name, p, w, volumeProfile);
        }
        return s;
    }

    private static void Apply(Settings s, string effect, UnityPostParam p, float w, bool volumeProfile)
    {
        float Num(float current) => current + (p.Number - current) * w;
        float4 Vec(float4 current) => new(current.x + (p.Vector.x - current.x) * w, current.y + (p.Vector.y - current.y) * w,
            current.z + (p.Vector.z - current.z) * w, current.w + (p.Vector.w - current.w) * w);
        switch (volumeProfile ? effect + "." + p.Name : p.Name)
        {
            case "enabled":
                s.Enabled = p.Number != 0f;
                break;
            case "gradingMode":
                s.Mode = (int)p.Number;
                break;
            case "tonemapper":
            case "Tonemapping.mode":
                s.Tonemapper = (int)p.Number;
                break;
            case "toneCurveToeStrength": s.ToeStrength = Num(s.ToeStrength); break;
            case "toneCurveToeLength": s.ToeLength = Num(s.ToeLength); break;
            case "toneCurveShoulderStrength": s.ShoulderStrength = Num(s.ShoulderStrength); break;
            case "toneCurveShoulderLength": s.ShoulderLength = Num(s.ShoulderLength); break;
            case "toneCurveShoulderAngle": s.ShoulderAngle = Num(s.ShoulderAngle); break;
            case "toneCurveGamma": s.CurveGamma = Num(s.CurveGamma); break;
            case "ldrLut":
            case "ColorLookup.texture":
                s.LowTable = p.Texture;
                break;
            case "ldrLutContribution":
            case "ColorLookup.contribution":
                s.LowContribution = Num(s.LowContribution);
                break;
            case "externalLut":
                s.ExternalTable = p.Texture;
                break;
            case "temperature":
            case "WhiteBalance.temperature":
                s.Temperature = Num(s.Temperature);
                break;
            case "tint":
            case "WhiteBalance.tint":
                s.Tint = Num(s.Tint);
                break;
            case "colorFilter":
            case "ColorAdjustments.colorFilter":
                s.Filter = Vec(s.Filter);
                break;
            case "hueShift":
            case "ColorAdjustments.hueShift":
                s.HueShift = Num(s.HueShift);
                break;
            case "saturation":
            case "ColorAdjustments.saturation":
                s.Saturation = Num(s.Saturation);
                break;
            case "brightness": s.Brightness = Num(s.Brightness); break;
            case "postExposure":
            case "ColorAdjustments.postExposure":
                s.PostExposure = Num(s.PostExposure);
                break;
            case "contrast":
            case "ColorAdjustments.contrast":
                s.Contrast = Num(s.Contrast);
                break;
            case "mixerRedOutRedIn" or "ChannelMixer.redOutRedIn": s.MixRed.x = Num(s.MixRed.x); break;
            case "mixerRedOutGreenIn" or "ChannelMixer.redOutGreenIn": s.MixRed.y = Num(s.MixRed.y); break;
            case "mixerRedOutBlueIn" or "ChannelMixer.redOutBlueIn": s.MixRed.z = Num(s.MixRed.z); break;
            case "mixerGreenOutRedIn" or "ChannelMixer.greenOutRedIn": s.MixGreen.x = Num(s.MixGreen.x); break;
            case "mixerGreenOutGreenIn" or "ChannelMixer.greenOutGreenIn": s.MixGreen.y = Num(s.MixGreen.y); break;
            case "mixerGreenOutBlueIn" or "ChannelMixer.greenOutBlueIn": s.MixGreen.z = Num(s.MixGreen.z); break;
            case "mixerBlueOutRedIn" or "ChannelMixer.blueOutRedIn": s.MixBlue.x = Num(s.MixBlue.x); break;
            case "mixerBlueOutGreenIn" or "ChannelMixer.blueOutGreenIn": s.MixBlue.y = Num(s.MixBlue.y); break;
            case "mixerBlueOutBlueIn" or "ChannelMixer.blueOutBlueIn": s.MixBlue.z = Num(s.MixBlue.z); break;
            case "lift" or "LiftGammaGain.lift": s.Lift = Vec(s.Lift); break;
            case "gamma" or "LiftGammaGain.gamma": s.Gamma = Vec(s.Gamma); break;
            case "gain" or "LiftGammaGain.gain": s.Gain = Vec(s.Gain); break;
            case "active":
                break;
            default:
                s.Unread.Add(effect + "." + p.Name);
                break;
        }
    }

    // cellCentred writes texel i for input (i + 0.5)/n, a table the card samples straight at the colour. otherwise
    // texel i holds input i/(n-1) like every authored table
    public static UnityPostLook Bake(Settings s, Func<string, UnityPostTable?> table, int size = TableSize, bool cellCentred = false)
    {
        var look = new UnityPostLook { CellCentred = cellCentred };
        if (!s.Enabled)
            return look;

        look.FullRange = s.Mode != 0 || s.VolumeProfile;
        foreach (var name in s.Unread)
            look.Unread.Add(name);

        UnityPostTable? strip = null;
        if (s.LowTable != null && s.LowContribution > 0f && (!look.FullRange || s.VolumeProfile))
        {
            strip = table(s.LowTable);
            if (strip == null)
                look.Unread.Add("ColorGrading.ldrLut");
        }
        if (look.FullRange)
        {
            look.ExposureEV = s.PostExposure;
            look.Curve = (UnityPostCurve)System.Math.Clamp(s.Tonemapper, 0, 3);
            look.ToeStrength = s.ToeStrength;
            look.ToeLength = s.ToeLength;
            look.ShoulderStrength = s.ShoulderStrength;
            look.ShoulderLength = s.ShoulderLength;
            look.ShoulderAngle = s.ShoulderAngle;
            look.CurveGamma = s.CurveGamma;
            if (s.Mode == 2)
            {
                look.Unread.Add("ColorGrading.externalLut");
                look.Approximate = true;
            }
        }

        var p = Prepare(s, look.FullRange);
        bool ops = !IsPlain(s, look.FullRange);
        if (strip == null && !ops)
            return look;
        if (look.FullRange && ops)
            look.Approximate = true;

        int n = System.Math.Clamp(size, 2, 256);
        var level = new byte[n * n * n * 4];
        for (int z = 0; z < n; z++)
        {
            for (int y = 0; y < n; y++)
            {
                for (int x = 0; x < n; x++)
                {
                    var c = cellCentred
                        ? new float3((x + 0.5f) / n, (y + 0.5f) / n, (z + 0.5f) / n)
                        : new float3(x / (float)(n - 1), y / (float)(n - 1), z / (float)(n - 1));
                    var graded = !look.FullRange ? GradeLow(p, strip, s.LowContribution, c) : ops ? GradeFull(p, c) : c;
                    if (look.FullRange && strip != null)
                        graded += (SampleTable(strip.Texels, graded) - graded) * s.LowContribution;
                    VolumeTexels.Write(level, VolumeTexelFormat.Rgba8, (z * n + y) * n + x, new colorHDR(graded.x, graded.y, graded.z, 1f));
                }
            }
        }
        look.Table = VolumeTexels.Create(n, n, n, VolumeTexelFormat.Rgba8, level);
        return look;
    }

    private static bool IsPlain(Settings s, bool fullRange) =>
        s.Temperature == 0f && s.Tint == 0f && s.Filter.x == 1f && s.Filter.y == 1f && s.Filter.z == 1f && s.HueShift == 0f
        && s.Saturation == 0f && s.Contrast == 0f && (fullRange || s.Brightness == 0f)
        && s.MixRed == new float3(100f, 0f, 0f) && s.MixGreen == new float3(0f, 100f, 0f) && s.MixBlue == new float3(0f, 0f, 100f)
        && s.Lift == new float4(1f, 1f, 1f, 0f) && s.Gamma == new float4(1f, 1f, 1f, 0f) && s.Gain == new float4(1f, 1f, 1f, 0f);

    // full range scales the wheels down before turning them into offsets, low range takes them as they are
    private static Prepared Prepare(Settings s, bool fullRange)
    {
        float wheelLift = fullRange ? 0.2f : 1f;
        float wheelRest = fullRange ? 0.8f : 1f;
        return new Prepared(
            (s.Brightness + 100f) / 100f,
            s.Contrast / 100f + 1f,
            ColorBalance(s.Temperature, s.Tint),
            new float3(s.Filter.x, s.Filter.y, s.Filter.z),
            s.MixRed * 0.01f, s.MixGreen * 0.01f, s.MixBlue * 0.01f,
            ToLift(Scale(s.Lift, wheelLift)),
            ToInverseGamma(Scale(s.Gamma, wheelRest)),
            ToGain(Scale(s.Gain, wheelRest)),
            s.HueShift / 360f,
            s.Saturation / 100f + 1f);
    }

    private static float4 Scale(float4 v, float k) => new(v.x * k, v.y * k, v.z * k, v.w * k);

    // c = display encoded colour in, display encoded colour out
    private static float3 GradeLow(in Prepared p, UnityPostTable? strip, float contribution, float3 c)
    {
        if (strip != null)
        {
            var looked = SampleTable(strip.Texels, c);
            c += (looked - c) * contribution;
        }
        c *= p.Brightness;
        c = (c - new float3(LowMidGrey)) * p.Contrast + new float3(LowMidGrey);
        c = Common(p, c);
        return Saturate(c);
    }

    // the same steps on light rather than display values, contrast about 18% grey in log2
    private static float3 GradeFull(in Prepared p, float3 c)
    {
        var light = new float3(SrgbToLinear(c.x), SrgbToLinear(c.y), SrgbToLinear(c.z));
        if (p.Contrast != 1f)
            light = new float3(Spread(light.x, p.Contrast), Spread(light.y, p.Contrast), Spread(light.z, p.Contrast));
        light = Saturate(Common(p, light));
        return new float3(LinearToSrgb(light.x), LinearToSrgb(light.y), LinearToSrgb(light.z));
    }

    private static float Spread(float v, float contrast) =>
        v <= 0f ? 0f : FullMidGrey * MathF.Pow(2f, MathF.Log2(v / FullMidGrey) * contrast);

    private static float3 Common(in Prepared p, float3 c)
    {
        c = WhiteBalance(c, p.Balance);
        c *= p.Filter;
        c = new float3(Dot(c, p.MixRed), Dot(c, p.MixGreen), Dot(c, p.MixBlue));
        c = c * p.Gain + p.Lift;
        c = new float3(SignedPow(c.x, p.InverseGamma.x), SignedPow(c.y, p.InverseGamma.y), SignedPow(c.z, p.InverseGamma.z));
        c = new float3(MathF.Max(c.x, 0f), MathF.Max(c.y, 0f), MathF.Max(c.z, 0f));

        var hsv = RgbToHsv(c);
        float hue = hsv.x + p.Hue;
        hsv.x = hue < 0f ? hue + 1f : hue > 1f ? hue - 1f : hue;
        c = HsvToRgb(hsv);

        float luma = Luminance(c);
        return new float3(luma) + (c - new float3(luma)) * p.Saturation;
    }

    private static float SignedPow(float v, float power) => MathF.Sign(v) * MathF.Pow(MathF.Abs(v), power);

    private static float Dot(float3 a, float3 b) => a.x * b.x + a.y * b.y + a.z * b.z;

    private static float3 Saturate(float3 c) => new(System.Math.Clamp(c.x, 0f, 1f), System.Math.Clamp(c.y, 0f, 1f), System.Math.Clamp(c.z, 0f, 1f));

    public static float Luminance(float3 c) => c.x * 0.2126729f + c.y * 0.7151522f + c.z * 0.072175f;

    public static float SrgbToLinear(float c) => c <= 0.04045f ? c / 12.92f : MathF.Pow((c + 0.055f) / 1.055f, 2.4f);

    public static float LinearToSrgb(float c) => c <= 0.0031308f ? c * 12.92f : 1.055f * MathF.Pow(c, 1f / 2.4f) - 0.055f;

    // light to cone response and back by rows, white balance scales the cones
    private static readonly float3[] ToCones =
    {
        new(0.390405f, 0.549941f, 0.00892632f),
        new(0.0708416f, 0.963172f, 0.00135775f),
        new(0.0231082f, 0.128021f, 0.936245f),
    };

    private static readonly float3[] FromCones =
    {
        new(2.85847f, -1.62879f, -0.024891f),
        new(-0.210182f, 1.1582f, 0.000324281f),
        new(-0.041812f, -0.118169f, 1.06867f),
    };

    public static float3 WhiteBalance(float3 c, float3 balance) => Multiply(FromCones, Multiply(ToCones, c) * balance);

    private static float3 Multiply(float3[] rows, float3 v) => new(Dot(rows[0], v), Dot(rows[1], v), Dot(rows[2], v));

    // temperature and tint (-100..100) as cone scales that move the daylight white point, 1 1 1 at 0 0
    public static float3 ColorBalance(float temperature, float tint)
    {
        float t1 = temperature / 60f;
        float t2 = tint / 60f;
        float x = 0.31271f - t1 * (t1 < 0f ? 0.1f : 0.05f);
        float y = 2.87f * x - 3f * x * x - 0.27509507f + t2 * 0.05f;
        var daylight = new float3(0.949237f, 1.03542f, 1.08728f);
        var moved = XyToCones(x, y);
        return new float3(daylight.x / moved.x, daylight.y / moved.y, daylight.z / moved.z);
    }

    private static float3 XyToCones(float x, float y)
    {
        float bigX = x / y;
        float bigZ = (1f - x - y) / y;
        return new float3(
            0.7328f * bigX + 0.4296f - 0.1624f * bigZ,
            -0.7036f * bigX + 1.6975f + 0.0061f * bigZ,
            0.003f * bigX + 0.0136f + 0.9834f * bigZ);
    }

    // a wheel is a colour plus a master offset in w, the colour's own brightness taken out first
    public static float3 ToLift(float4 wheel)
    {
        var tinted = Tint(wheel);
        return tinted + new float3(wheel.w);
    }

    public static float3 ToGain(float4 wheel)
    {
        var tinted = Tint(wheel);
        return tinted + new float3(wheel.w + 1f);
    }

    public static float3 ToInverseGamma(float4 wheel)
    {
        var g = Tint(wheel) + new float3(wheel.w + 1f);
        return new float3(1f / MathF.Max(g.x, 1e-3f), 1f / MathF.Max(g.y, 1e-3f), 1f / MathF.Max(g.z, 1e-3f));
    }

    private static float3 Tint(float4 wheel)
    {
        float luma = wheel.x * 0.2126f + wheel.y * 0.7152f + wheel.z * 0.0722f;
        return new float3(wheel.x - luma, wheel.y - luma, wheel.z - luma);
    }

    public static float3 RgbToHsv(float3 c)
    {
        float4 p = c.z <= c.y ? new float4(c.y, c.z, 0f, -1f / 3f) : new float4(c.z, c.y, -1f, 2f / 3f);
        float4 q = p.x <= c.x ? new float4(c.x, p.y, p.z, p.x) : new float4(p.x, p.y, p.w, c.x);
        float d = q.x - MathF.Min(q.w, q.y);
        return new float3(MathF.Abs(q.z + (q.w - q.y) / (6f * d + HsvEpsilon)), d / (q.x + HsvEpsilon), q.x);
    }

    public static float3 HsvToRgb(float3 c)
    {
        float Channel(float k)
        {
            float f = c.x + k;
            f -= MathF.Floor(f);
            float v = System.Math.Clamp(MathF.Abs(f * 6f - 3f) - 1f, 0f, 1f);
            return c.z * (1f + (v - 1f) * c.y);
        }
        return new float3(Channel(1f), Channel(2f / 3f), Channel(1f / 3f));
    }

    // texel i holds input i/(n-1), trilinear between the eight around c
    public static float3 SampleTable(VolumeTexels t, float3 c)
    {
        float fx = System.Math.Clamp(c.x, 0f, 1f) * (t.Width - 1);
        float fy = System.Math.Clamp(c.y, 0f, 1f) * (t.Height - 1);
        float fz = System.Math.Clamp(c.z, 0f, 1f) * (t.Depth - 1);
        int x0 = (int)fx, y0 = (int)fy, z0 = (int)fz;
        int x1 = System.Math.Min(x0 + 1, t.Width - 1), y1 = System.Math.Min(y0 + 1, t.Height - 1), z1 = System.Math.Min(z0 + 1, t.Depth - 1);
        float tx = fx - x0, ty = fy - y0, tz = fz - z0;
        float3 At(int x, int y, int z)
        {
            var v = t.Texel(x, y, z);
            return new float3(v.r, v.g, v.b);
        }
        static float3 Mix(float3 a, float3 b, float k) => a + (b - a) * k;
        var front = Mix(Mix(At(x0, y0, z0), At(x1, y0, z0), tx), Mix(At(x0, y1, z0), At(x1, y1, z0), tx), ty);
        var back = Mix(Mix(At(x0, y0, z1), At(x1, y0, z1), tx), Mix(At(x0, y1, z1), At(x1, y1, z1), tx), ty);
        return Mix(front, back, tz);
    }
}
