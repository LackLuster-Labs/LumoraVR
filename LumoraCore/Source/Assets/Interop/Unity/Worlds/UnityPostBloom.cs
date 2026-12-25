// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Core.Assets.Interop.Unity;

// a profile's bloom settled over its volumes and put in our terms. both formats add the glow on top and keep the
// threshold and clamp in gamma. the older one sums one blurred picture per pyramid level, as many levels as its
// diffusion over a 1024 wide half eye, and takes 2^(intensity/10) - 1 of that. the renderer here adds about 1.3 times
// the blur, so strength and spread come across close, not exact -xlinka
internal sealed class UnityPostBloom
{
    private const float OurGlow = 1.3f;
    private const float ClampCeiling = 256f;

    public float Intensity;
    public float Threshold;
    public float Softness;
    public float Spread;
    public float Clamp;
    public float3 Tint;
    public string? Dirt;
    public float DirtIntensity;
    public readonly List<string> Unread = new();

    // null when the layers leave bloom off
    public static UnityPostBloom? Settle(IEnumerable<(UnityPostEffect Effect, float Weight, bool VolumeProfile)> layers)
    {
        bool started = false, enabled = false, volumeProfile = false;
        float intensity = 0f, threshold = 1f, knee = 0.5f, clamp = 65472f, diffusion = 7f, scatter = 0.7f, anamorphic = 0f, dirtIntensity = 0f;
        var color = new float3(1f, 1f, 1f);
        string? dirt = null;
        foreach (var (effect, weight, newer) in layers)
        {
            if (!effect.Active || effect.Name != "Bloom" || !(weight > 0f))
                continue;
            if (!started)
            {
                started = true;
                volumeProfile = newer;
                if (newer)
                    threshold = 0.9f;
            }
            // a newer format effect is on by being there
            if (newer)
                enabled = true;
            float w = MathF.Min(weight, 1f);
            foreach (var p in effect.Overridden)
            {
                float Num(float current) => current + (p.Number - current) * w;
                switch (p.Name)
                {
                    case "enabled": enabled = p.Number != 0f; break;
                    case "intensity": intensity = Num(intensity); break;
                    case "threshold": threshold = Num(threshold); break;
                    case "softKnee": knee = Num(knee); break;
                    case "clamp": clamp = Num(clamp); break;
                    case "diffusion": diffusion = Num(diffusion); break;
                    case "scatter": scatter = Num(scatter); break;
                    case "anamorphicRatio": anamorphic = Num(anamorphic); break;
                    case "dirtIntensity": dirtIntensity = Num(dirtIntensity); break;
                    case "color" or "tint":
                        color += (new float3(p.Vector.x, p.Vector.y, p.Vector.z) - color) * w;
                        break;
                    case "dirtTexture":
                        dirt = p.Texture;
                        break;
                }
            }
        }
        if (!enabled)
            return null;

        float linearThreshold = UnityPostGrade.SrgbToLinear(MathF.Max(0f, threshold));
        var bloom = new UnityPostBloom
        {
            Clamp = MathF.Min(UnityPostGrade.SrgbToLinear(MathF.Max(0f, clamp)), ClampCeiling),
            Tint = new float3(UnityPostGrade.SrgbToLinear(color.x), UnityPostGrade.SrgbToLinear(color.y), UnityPostGrade.SrgbToLinear(color.z)),
            Dirt = dirt,
            DirtIntensity = MathF.Max(0f, dirtIntensity),
        };
        if (volumeProfile)
        {
            // one blended picture, a fixed knee of half the threshold either side
            bloom.Intensity = MathF.Max(0f, intensity) / OurGlow;
            bloom.Threshold = linearThreshold * 0.5f;
            bloom.Softness = linearThreshold;
            bloom.Spread = System.Math.Clamp(scatter, 0f, 1f);
        }
        else
        {
            float levels = System.Math.Clamp(MathF.Floor(diffusion), 1f, 16f);
            float k = System.Math.Clamp(knee, 0f, 1f);
            bloom.Intensity = (MathF.Pow(2f, MathF.Max(0f, intensity) / 10f) - 1f) * levels / OurGlow;
            bloom.Threshold = linearThreshold * (1f - k);
            bloom.Softness = 2f * linearThreshold * k;
            bloom.Spread = System.Math.Clamp((diffusion - 2f) / 10f, 0f, 1f);
        }
        if (anamorphic != 0f)
            bloom.Unread.Add("Bloom.anamorphicRatio");
        return bloom;
    }

    public bool SameAs(UnityPostBloom? other) => other != null && Intensity == other.Intensity && Threshold == other.Threshold
        && Softness == other.Softness && Spread == other.Spread && Clamp == other.Clamp && Tint == other.Tint && Dirt == other.Dirt
        && DirtIntensity == other.DirtIntensity;
}
