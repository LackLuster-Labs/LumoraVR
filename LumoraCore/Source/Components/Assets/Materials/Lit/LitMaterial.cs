// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

[ComponentCategory("Assets/Materials/PBS")]
public class LitMaterial : MaterialProvider, ICommonMaterial
{
    [OldName("TextureScale")]
    public readonly Sync<float2> Tiling;

    [OldName("TextureOffset")]
    public readonly Sync<float2> TilingOffset;

    [OldName("AlbedoColor")]
    public readonly Sync<colorHDR> BaseColor;

    [OldName("AlbedoTexture")]
    public readonly AssetRef<TextureAsset> BaseTexture;

    // 0 = dielectric, 1 = metal
    [Range(0f, 1f, "0.00", soft: true)]
    public readonly Sync<float> Metallic;

    // 0 = rough, 1 = smooth, turned into roughness for godot
    [Range(0f, 1f, "0.00", soft: true)]
    public readonly Sync<float> Smoothness;

    // R = metallic, A = smoothness
    [OldName("MetallicMap")]
    public readonly AssetRef<TextureAsset> MetallicTexture;

    public readonly Sync<bool> SlidersScaleMap;

    [OldName("NormalMap")]
    public readonly AssetRef<TextureAsset> NormalTexture;

    [OldName("NormalScale")]
    public readonly Sync<float> NormalStrength;

    [OldName("EmissiveColor")]
    public readonly Sync<colorHDR> GlowColor;

    [OldName("EmissiveMap")]
    public readonly AssetRef<TextureAsset> GlowTexture;

    [OldName("OcclusionMap")]
    public readonly AssetRef<TextureAsset> OcclusionTexture;

    public readonly Sync<BlendMode> BlendMode;

    public readonly Sync<float> AlphaCutoff;

    public readonly Sync<Culling> Culling;

    // -1 = default
    public readonly Sync<int> RenderQueue;

    [OldName("DetailTextureScale")]
    public readonly Sync<float2> DetailTiling;
    [OldName("DetailTextureOffset")]
    public readonly Sync<float2> DetailTilingOffset;
    [OldName("DetailAlbedoTexture")]
    public readonly AssetRef<TextureAsset> DetailBaseTexture;
    [OldName("DetailNormalMap")]
    public readonly AssetRef<TextureAsset> DetailNormalTexture;
    [OldName("DetailNormalScale")]
    public readonly Sync<float> DetailNormalStrength;

    [OldName("HeightMap")]
    public readonly AssetRef<TextureAsset> HeightTexture;
    [OldName("HeightScale")]
    public readonly Sync<float> HeightStrength;

    [OldName("OffsetFactor")]
    public readonly Sync<float> DepthOffsetSlope;
    [OldName("OffsetUnits")]
    public readonly Sync<float> DepthOffsetUnits;

    protected override MaterialType MaterialType => MaterialType.Lit;

    public colorHDR Color
    {
        get => BaseColor.Value;
        set => BaseColor.Value = value;
    }

    public IAssetProvider<TextureAsset> MainTexture
    {
        get => BaseTexture.Target;
        set => BaseTexture.Target = value;
    }

    public LitMaterial()
    {
        Tiling = new Sync<float2>(this, float2.One);
        TilingOffset = new Sync<float2>(this, float2.Zero);

        BaseColor = new Sync<colorHDR>(this, colorHDR.White);
        BaseTexture = new AssetRef<TextureAsset>(this);

        // smoothness default 0.25 so roughness 0.75, 0.5 made untextured imports way too glossy -xlinka
        Metallic = new Sync<float>(this, 0.0f);
        Smoothness = new Sync<float>(this, 0.25f);
        MetallicTexture = new AssetRef<TextureAsset>(this);
        SlidersScaleMap = new Sync<bool>(this, false);

        NormalTexture = new AssetRef<TextureAsset>(this);
        NormalStrength = new Sync<float>(this, 1.0f);

        GlowColor = new Sync<colorHDR>(this, colorHDR.Black);
        GlowTexture = new AssetRef<TextureAsset>(this);

        OcclusionTexture = new AssetRef<TextureAsset>(this);

        BlendMode = new Sync<BlendMode>(this, Assets.BlendMode.Opaque);
        AlphaCutoff = new Sync<float>(this, 0.5f);
        Culling = new Sync<Culling>(this, Assets.Culling.Back);
        RenderQueue = new Sync<int>(this, -1);

        // scale 1 and no texture = no detail layer
        DetailTiling = new Sync<float2>(this, float2.One);
        DetailTilingOffset = new Sync<float2>(this, float2.Zero);
        DetailBaseTexture = new AssetRef<TextureAsset>(this);
        DetailNormalTexture = new AssetRef<TextureAsset>(this);
        DetailNormalStrength = new Sync<float>(this, 1.0f);

        HeightTexture = new AssetRef<TextureAsset>(this);
        HeightStrength = new Sync<float>(this, 0.02f);

        DepthOffsetSlope = new Sync<float>(this, 0f);
        DepthOffsetUnits = new Sync<float>(this, 0f);

        BaseUV = new Sync<TextureUVChannel>(this, TextureUVChannel.UV1);
        GlowUV = new Sync<TextureUVChannel>(this, TextureUVChannel.UV1);
    }

    [OldName("AlbedoUV")]
    public readonly Sync<TextureUVChannel> BaseUV;
    [OldName("EmissiveUV")]
    public readonly Sync<TextureUVChannel> GlowUV;

    private bool _generatedVariant;

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        asset.SetBlendMode(BlendMode.Value);
        asset.SetCulling(Culling.Value);
        _generatedVariant = MaterialVariantSource.Apply(asset,
            MaterialVariantSource.Metallic(BlendMode.Value, Culling.Value, DepthOffsetSlope.Value != 0f || DepthOffsetUnits.Value != 0f),
            MaterialVariantSource.MetallicFile(BlendMode.Value, Culling.Value), _generatedVariant);
        asset.SetFloat("AlphaCutoff", AlphaCutoff.Value);
        asset.SetFloat("RenderQueue", RenderQueue.Value);

        asset.SetFloat2("TextureScale", Tiling.Value);
        asset.SetFloat2("TextureOffset", TilingOffset.Value);
        asset.SetInt("albedo_uv", (int)BaseUV.Value);
        asset.SetInt("emissive_uv", (int)GlowUV.Value);

        asset.SetColor("AlbedoColor", BaseColor.Value);
        asset.SetTexture("AlbedoTexture", BaseTexture.Asset);

        asset.SetFloat("Metallic", Metallic.Value);
        asset.SetFloat("Smoothness", Smoothness.Value);
        asset.SetTexture("MetallicMap", MetallicTexture.Asset);
        asset.SetBool("SlidersScaleMap", SlidersScaleMap.Value);

        asset.SetTexture("NormalMap", NormalTexture.Asset);
        asset.SetFloat("NormalScale", NormalStrength.Value);

        asset.SetColor("EmissiveColor", GlowColor.Value);
        asset.SetTexture("EmissiveMap", GlowTexture.Asset);

        asset.SetTexture("OcclusionMap", OcclusionTexture.Asset);

        asset.SetFloat2("DetailTextureScale", DetailTiling.Value);
        asset.SetFloat2("DetailTextureOffset", DetailTilingOffset.Value);
        asset.SetTexture("DetailAlbedoTexture", DetailBaseTexture.Asset);
        asset.SetTexture("DetailNormalMap", DetailNormalTexture.Asset);
        asset.SetFloat("DetailNormalScale", DetailNormalStrength.Value);

        asset.SetTexture("HeightMap", HeightTexture.Asset);
        asset.SetFloat("HeightScale", HeightStrength.Value);

        asset.SetFloat("OffsetFactor", DepthOffsetSlope.Value);
        asset.SetFloat("OffsetUnits", DepthOffsetUnits.Value);
    }
}
