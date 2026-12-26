// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Assets;

// always blended, reading depth means drawing after the opaque world
// writes no depth or it reads itself back as the thing it intersects -xlinka
[ComponentCategory("Assets/Materials/PBS")]
public class LitIntersectGlowMaterial : LitSurfaceBase
{
    [Group("Intersect")]
    [OldName("IntersectAlbedoColor")]
    public readonly Sync<colorHDR> IntersectColor;

    [Group("Intersect")]
    [OldName("IntersectEmissiveColor")]
    public readonly Sync<colorHDR> IntersectGlowColor;

    [Group("Intersect")]
    [Quantity(typeof(DistanceKind))]
    [OldName("BeginTransitionStart")]
    public readonly Sync<float> FadeInStart;

    [Group("Intersect")]
    [Quantity(typeof(DistanceKind))]
    [OldName("BeginTransitionEnd")]
    public readonly Sync<float> FadeInEnd;

    [Group("Intersect")]
    [Quantity(typeof(DistanceKind))]
    [OldName("EndTransitionStart")]
    public readonly Sync<float> FadeOutStart;

    [Group("Intersect")]
    [Quantity(typeof(DistanceKind))]
    [OldName("EndTransitionEnd")]
    public readonly Sync<float> FadeOutEnd;

    protected override LitSurfaceFeatures Features => LitSurfaceFeatures.Intersect;

    public LitIntersectGlowMaterial() : base(Assets.Culling.Back, Assets.AlphaHandling.AlphaBlend)
    {
        IntersectColor = new Sync<colorHDR>(this, colorHDR.White);
        IntersectGlowColor = new Sync<colorHDR>(this, new colorHDR(1.2f, 0.8f, 0.8f, 1f));
        FadeInStart = new Sync<float>(this, 0f);
        FadeInEnd = new Sync<float>(this, 0f);
        FadeOutStart = new Sync<float>(this, 0.01f);
        FadeOutEnd = new Sync<float>(this, 0.01f);
    }

    protected override void UpdateEffect(MaterialAsset asset)
    {
        asset.SetColor("IntersectAlbedoColor", IntersectColor.Value);
        asset.SetColor("IntersectEmissiveColor", IntersectGlowColor.Value);
        asset.SetFloat("BeginTransitionStart", FadeInStart.Value);
        asset.SetFloat("BeginTransitionEnd", FadeInEnd.Value);
        asset.SetFloat("EndTransitionStart", FadeOutStart.Value);
        asset.SetFloat("EndTransitionEnd", FadeOutEnd.Value);
    }
}
