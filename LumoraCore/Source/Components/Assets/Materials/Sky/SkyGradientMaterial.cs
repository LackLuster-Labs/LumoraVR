// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Assets;

[ComponentCategory("Assets/Materials/Sky")]
public class SkyGradientMaterial : MaterialProvider, ISkyboxMaterial
{
    [Group("Gradient")]
    public readonly Sync<color> TopColor;
    public readonly Sync<color> HorizonColor;
    public readonly Sync<color> BottomColor;

    // direction the sunlight comes FROM, needn't be normalized
    [Group("Sun")]
    public readonly Sync<color> SunColor;
    public readonly Sync<float3> SunDirection;
    [Range(0f, 0.5f, "0.000")]
    [Quantity(typeof(AngleKind), "°")]
    public readonly Sync<float> SunSize;
    [Range(0f, 16f, "0.00")]
    public readonly Sync<float> SunIntensity;
    [Range(1f, 512f, "0")]
    public readonly Sync<float> SunGlowPower;

    protected override MaterialType MaterialType => MaterialType.SkyGradient;

    public SkyGradientMaterial()
    {
        TopColor = new Sync<color>(this, new color(0.06f, 0.16f, 0.32f, 1f));
        HorizonColor = new Sync<color>(this, new color(0.38f, 0.74f, 0.90f, 1f));
        BottomColor = new Sync<color>(this, new color(0.015f, 0.045f, 0.08f, 1f));
        SunColor = new Sync<color>(this, new color(1.0f, 0.82f, 0.48f, 1f));
        SunDirection = new Sync<float3>(this, new float3(-0.38f, 0.58f, -0.72f));
        SunSize = new Sync<float>(this, 0.032f);
        SunIntensity = new Sync<float>(this, 1.8f);
        SunGlowPower = new Sync<float>(this, 96f);
    }

    public void CopyFrom(GradientSkybox sky)
    {
        TopColor.Value = sky.TopColor.Value;
        HorizonColor.Value = sky.HorizonColor.Value;
        BottomColor.Value = sky.BottomColor.Value;
        SunColor.Value = sky.SunColor.Value;
        SunDirection.Value = sky.SunDirection.Value;
        SunSize.Value = sky.SunSize.Value;
        SunIntensity.Value = sky.SunIntensity.Value;
        SunGlowPower.Value = sky.SunGlowPower.Value;
    }

    private (color, color, color, color, float3, float, float) _radianceOf;
    private SphericalHarmonicsL2 _radiance;
    private bool _radianceKept;

    // the light this sky gives a probe or the ambient, nine linear RGB coefficients
    // the same sum its shader draws in the radiance pass, gradient plus sun glow and no disc, so a probe sees what
    // lights the world - xlinka
    public SphericalHarmonicsL2 Radiance()
    {
        var key = (TopColor.Value, HorizonColor.Value, BottomColor.Value, SunColor.Value, SunDirection.Value, SunIntensity.Value,
            SunGlowPower.Value);
        if (_radianceKept && key.Equals(_radianceOf))
            return _radiance;
        var top = Linear(key.Item1);
        var horizon = Linear(key.Item2);
        var bottom = Linear(key.Item3);
        var sun = Linear(key.Item4) * key.Item6;
        var toward = key.Item5.LengthSquared > 1e-12f ? key.Item5.Normalized : float3.Up;
        float power = key.Item7 * 0.22f;
        _radiance = CubemapHarmonics.Project(direction =>
        {
            float height = System.Math.Clamp(direction.y * 0.5f + 0.5f, 0f, 1f);
            var lower = Mix(bottom, horizon, Smooth(0f, 0.58f, height));
            var sky = Mix(lower, top, Smooth(0.42f, 1f, height));
            float facing = System.Math.Clamp(float3.Dot(direction, toward), 0f, 1f);
            return sky + sun * (System.MathF.Pow(facing, power) * 0.18f);
        });
        _radianceOf = key;
        _radianceKept = true;
        return _radiance;
    }

    private static float3 Linear(color c)
        => new(ColorSpace.GammaToLinear(c.r), ColorSpace.GammaToLinear(c.g), ColorSpace.GammaToLinear(c.b));

    private static float3 Mix(float3 a, float3 b, float t) => a + (b - a) * t;

    private static float Smooth(float edge0, float edge1, float x)
    {
        float t = System.Math.Clamp((x - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        asset.SetColor("TopColor", (colorHDR)TopColor.Value);
        asset.SetColor("HorizonColor", (colorHDR)HorizonColor.Value);
        asset.SetColor("BottomColor", (colorHDR)BottomColor.Value);
        asset.SetColor("SunColor", (colorHDR)SunColor.Value);
        asset.SetFloat3("SunDirection", SunDirection.Value);
        asset.SetFloat("SunSize", SunSize.Value);
        asset.SetFloat("SunIntensity", SunIntensity.Value);
        asset.SetFloat("SunGlowPower", SunGlowPower.Value);
    }
}
