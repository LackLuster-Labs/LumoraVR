// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

// the glow round bright light. the viewer's own Bloom setting still scales it and at 0 turns it off everywhere, a world
// at Intensity 0 turns it off in that world. never drawn on standalone headsets - xlinka
[ComponentCategory("Rendering/Post Processing")]
public class BloomEffect : PostLookEffect
{
    // 0.5 is what the viewer's setting is measured against, a world left at 0.5 glows the way each viewer set it
    [Range(0f, 4f, "0.00")]
    public readonly Sync<float?> Intensity;

    // light level where the glow starts, 1 is white
    [Range(0f, 8f, "0.00")]
    public readonly Sync<float?> Threshold;

    // how much brighter than Threshold the light has to be before it glows fully, 0 is a hard edge
    [Range(0f, 8f, "0.00")]
    public readonly Sync<float?> Softness;

    // 0 keeps the glow tight, 1 spreads it wide
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float?> Spread;

    // brightest light that feeds the glow, stops a few hot pixels flaring over everything
    [Range(0f, 256f, "0.0")]
    public readonly Sync<float?> Clamp;

    // multiplies the glow's colour, white leaves it
    public readonly Sync<colorHDR?> Tint;

    // a smudged lens, the glow shows extra where this picture is bright
    public readonly AssetRef<TextureAsset> Dirt;

    // how much extra glow the dirt adds where it is white
    [Range(0f, 10f, "0.00")]
    public readonly Sync<float?> DirtIntensity;

    public readonly Sync<BloomBlend?> Blend;

    public BloomEffect()
    {
        Intensity = new Sync<float?>(this, null);
        Threshold = new Sync<float?>(this, null);
        Softness = new Sync<float?>(this, null);
        Spread = new Sync<float?>(this, null);
        Clamp = new Sync<float?>(this, null);
        Tint = new Sync<colorHDR?>(this, null);
        Dirt = new AssetRef<TextureAsset>(this);
        DirtIntensity = new Sync<float?>(this, null);
        Blend = new Sync<BloomBlend?>(this, null);
    }

    public override void Contribute(PostLookLayer layer)
    {
        if (Intensity.Value is { } intensity)
            layer.BloomIntensity = intensity;
        if (Threshold.Value is { } threshold)
            layer.BloomThreshold = threshold;
        if (Softness.Value is { } softness)
            layer.BloomSoftness = softness;
        if (Spread.Value is { } spread)
            layer.BloomSpread = spread;
        if (Clamp.Value is { } clamp)
            layer.BloomClamp = clamp;
        if (Tint.Value is { } tint)
            layer.BloomTint = new float3(tint.r, tint.g, tint.b);
        if (Dirt.Asset is { } dirt)
            layer.BloomDirt = dirt;
        if (DirtIntensity.Value is { } dirtIntensity)
            layer.BloomDirtIntensity = dirtIntensity;
        if (Blend.Value is { } blend)
            layer.BloomBlend = blend;
    }
}
