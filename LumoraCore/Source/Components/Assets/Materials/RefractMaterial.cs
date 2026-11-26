// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Assets;

[ComponentCategory("Assets/Materials")]
public class RefractMaterial : MaterialProvider
{
    [Range(0f, 1f, "0.##")]
    public readonly Sync<float> RefractionStrength;
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> DepthBias;
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> DepthFadeDivisor;

    public readonly AssetRef<TextureAsset> NormalMap;
    public readonly Sync<float2> NormalTextureScale;
    public readonly Sync<float2> NormalTextureOffset;

    // additive/multiply mix the bent colour with the straight one behind it
    public readonly Sync<BlendMode> BlendMode;
    public readonly Sync<Culling> Culling;

    // -1 = queue 2900
    public readonly Sync<int> RenderQueue;

    protected override MaterialType MaterialType => MaterialType.Refract;

    public override bool UseLoadingPlaceholder => false;

    public RefractMaterial()
    {
        RefractionStrength = new Sync<float>(this, 0.05f);
        DepthBias = new Sync<float>(this, 0f);
        DepthFadeDivisor = new Sync<float>(this, 0.1f);
        NormalMap = new AssetRef<TextureAsset>(this);
        NormalTextureScale = new Sync<float2>(this, float2.One);
        NormalTextureOffset = new Sync<float2>(this, float2.Zero);
        BlendMode = new Sync<BlendMode>(this, Assets.BlendMode.Opaque);
        Culling = new Sync<Culling>(this, Assets.Culling.Back);
        RenderQueue = new Sync<int>(this, -1);
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        asset.SetBlendMode(BlendMode.Value);
        asset.SetCulling(Culling.Value);
        asset.SetFloat("RefractionStrength", RefractionStrength.Value);
        asset.SetFloat("DepthBias", DepthBias.Value);
        asset.SetFloat("DepthFadeDivisor", DepthFadeDivisor.Value);
        asset.SetTexture("NormalMap", NormalMap.Asset);
        var scale = NormalTextureScale.Value;
        var offset = NormalTextureOffset.Value;
        asset.SetFloat4("NormalMapTransform", new float4(scale.x, scale.y, offset.x, offset.y));
        asset.SetFloat("RenderQueue", RenderQueue.Value < 0 ? 2900 : RenderQueue.Value);
    }
}
