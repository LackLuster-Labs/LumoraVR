// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

// shade drawn in from the edges of the view, on desktop and in headsets, never on cameras. in a headset the middle is
// each eye's own centre of view. a Mask picture shades by itself instead of the shape - xlinka
[ComponentCategory("Rendering/Post Processing")]
public class Vignette : PostLookEffect
{
    // how far in from the corners the shade reaches, 0 none, 1 to the middle
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float?> Intensity;

    // how gradually the shade fades in, 0 a hard edge
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float?> Smoothness;

    // 1 round, 0 square cornered
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float?> Roundness;

    // on, the shape stays round on a wide view. off, it stretches with the view
    public readonly Sync<bool?> Rounded;

    // where the clear middle sits across the view, 0.5 0.5 is the middle
    public readonly Sync<float2?> Center;

    // black when unset
    public readonly Sync<colorHDR?> Color;

    // white stays clear, black takes the full shade, read across the view
    public readonly AssetRef<TextureAsset> Mask;

    // how much of the Mask's shade shows, 1 when unset
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float?> Opacity;

    public Vignette()
    {
        Intensity = new Sync<float?>(this, null);
        Smoothness = new Sync<float?>(this, null);
        Roundness = new Sync<float?>(this, null);
        Rounded = new Sync<bool?>(this, null);
        Center = new Sync<float2?>(this, null);
        Color = new Sync<colorHDR?>(this, null);
        Mask = new AssetRef<TextureAsset>(this);
        Opacity = new Sync<float?>(this, null);
    }

    public override void Contribute(PostLookLayer layer)
    {
        if (Intensity.Value is { } intensity)
            layer.VignetteIntensity = intensity;
        if (Smoothness.Value is { } smoothness)
            layer.VignetteSmoothness = smoothness;
        if (Roundness.Value is { } roundness)
            layer.VignetteRoundness = roundness;
        if (Rounded.Value is { } rounded)
            layer.VignetteRounded = rounded;
        if (Center.Value is { } center)
            layer.VignetteCenter = center;
        if (Color.Value is { } color)
            layer.VignetteColor = new float3(color.r, color.g, color.b);
        if (Mask.Asset is { } mask)
        {
            layer.VignetteMask = mask;
            layer.VignetteMasked = 1f;
        }
        if (Opacity.Value is { } opacity)
            layer.VignetteOpacity = opacity;
    }
}
