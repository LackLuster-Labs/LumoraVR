// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Assets;

[ComponentCategory("Assets/Materials/Screen Filters")]
public class ScreenRefractMaterial : MaterialProvider
{
    [Range(0f, 1f, "0.##")]
    [OldName("RefractionStrength")]
    public readonly Sync<float> RefractStrength;
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> DepthBias;
    [Quantity(typeof(DistanceKind))]
    [OldName("DepthFadeDivisor")]
    public readonly Sync<float> DepthFade;

    [OldName("NormalMap")]
    public readonly AssetRef<TextureAsset> NormalTexture;
    [OldName("NormalTextureScale")]
    public readonly Sync<float2> NormalTiling;
    [OldName("NormalTextureOffset")]
    public readonly Sync<float2> NormalTilingOffset;

    // additive/multiply mix the bent colour with the straight one behind it
    public readonly Sync<BlendMode> BlendMode;
    public readonly Sync<Culling> Culling;

    // -1 = queue 2900
    public readonly Sync<int> RenderQueue;

    protected override MaterialType MaterialType => MaterialType.Refract;

    public override bool UseLoadingPlaceholder => false;

    public ScreenRefractMaterial()
    {
        RefractStrength = new Sync<float>(this, 0.05f);
        DepthBias = new Sync<float>(this, 0f);
        DepthFade = new Sync<float>(this, 0.1f);
        NormalTexture = new AssetRef<TextureAsset>(this);
        NormalTiling = new Sync<float2>(this, float2.One);
        NormalTilingOffset = new Sync<float2>(this, float2.Zero);
        BlendMode = new Sync<BlendMode>(this, Assets.BlendMode.Opaque);
        Culling = new Sync<Culling>(this, Assets.Culling.Back);
        RenderQueue = new Sync<int>(this, -1);
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        asset.SetBlendMode(BlendMode.Value);
        asset.SetCulling(Culling.Value);
        asset.SetFloat("RefractionStrength", RefractStrength.Value);
        asset.SetFloat("DepthBias", DepthBias.Value);
        asset.SetFloat("DepthFadeDivisor", DepthFade.Value);
        asset.SetTexture("NormalMap", NormalTexture.Asset);
        var scale = NormalTiling.Value;
        var offset = NormalTilingOffset.Value;
        asset.SetFloat4("NormalMapTransform", new float4(scale.x, scale.y, offset.x, offset.y));
        asset.SetFloat("RenderQueue", RenderQueue.Value < 0 ? 2900 : RenderQueue.Value);
    }
}
