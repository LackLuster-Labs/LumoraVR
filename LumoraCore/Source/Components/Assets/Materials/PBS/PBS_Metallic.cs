// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

[ComponentCategory("Assets/Materials")]
public class PBS_Metallic : MaterialProvider, ICommonMaterial
{
    // TEXTURE TRANSFORM

    public readonly Sync<float2> TextureScale;

    public readonly Sync<float2> TextureOffset;

    // ALBEDO

    public readonly Sync<colorHDR> AlbedoColor;

    public readonly AssetRef<TextureAsset> AlbedoTexture;

    // METALLIC/ROUGHNESS

    // 0 = dielectric, 1 = metal
    public readonly Sync<float> Metallic;

    // 0 = rough, 1 = smooth. converted to roughness for Godot
    public readonly Sync<float> Smoothness;

    // R = metallic, A = smoothness
    public readonly AssetRef<TextureAsset> MetallicMap;

    public readonly Sync<bool> SlidersScaleMap;

    // NORMAL MAP

    public readonly AssetRef<TextureAsset> NormalMap;

    public readonly Sync<float> NormalScale;

    // EMISSION

    public readonly Sync<colorHDR> EmissiveColor;

    public readonly AssetRef<TextureAsset> EmissiveMap;

    // OCCLUSION

    public readonly AssetRef<TextureAsset> OcclusionMap;

    // BLEND SETTINGS

    public readonly Sync<BlendMode> BlendMode;

    public readonly Sync<float> AlphaCutoff;

    public readonly Sync<Culling> Culling;

    // -1 = default
    public readonly Sync<int> RenderQueue;

    // DETAIL LAYER
    public readonly Sync<float2> DetailTextureScale;
    public readonly Sync<float2> DetailTextureOffset;
    public readonly AssetRef<TextureAsset> DetailAlbedoTexture;
    public readonly AssetRef<TextureAsset> DetailNormalMap;
    public readonly Sync<float> DetailNormalScale;

    // PARALLAX
    public readonly AssetRef<TextureAsset> HeightMap;
    public readonly Sync<float> HeightScale;

    // DEPTH BIAS
    public readonly Sync<float> OffsetFactor;
    public readonly Sync<float> OffsetUnits;

    protected override MaterialType MaterialType => MaterialType.PBS_Metallic;

    // ICommonMaterial IMPLEMENTATION

    public colorHDR Color
    {
        get => AlbedoColor.Value;
        set => AlbedoColor.Value = value;
    }

    public IAssetProvider<TextureAsset> MainTexture
    {
        get => AlbedoTexture.Target;
        set => AlbedoTexture.Target = value;
    }

    public PBS_Metallic()
    {
        TextureScale = new Sync<float2>(this, float2.One);
        TextureOffset = new Sync<float2>(this, float2.Zero);

        AlbedoColor = new Sync<colorHDR>(this, colorHDR.White);
        AlbedoTexture = new AssetRef<TextureAsset>(this);

        // smoothness default 0.25 so roughness 0.75, 0.5 made untextured imports way too glossy -xlinka
        Metallic = new Sync<float>(this, 0.0f);
        Smoothness = new Sync<float>(this, 0.25f);
        MetallicMap = new AssetRef<TextureAsset>(this);
        SlidersScaleMap = new Sync<bool>(this, false);

        NormalMap = new AssetRef<TextureAsset>(this);
        NormalScale = new Sync<float>(this, 1.0f);

        EmissiveColor = new Sync<colorHDR>(this, colorHDR.Black);
        EmissiveMap = new AssetRef<TextureAsset>(this);

        OcclusionMap = new AssetRef<TextureAsset>(this);

        BlendMode = new Sync<BlendMode>(this, Assets.BlendMode.Opaque);
        AlphaCutoff = new Sync<float>(this, 0.5f);
        Culling = new Sync<Culling>(this, Assets.Culling.Back);
        RenderQueue = new Sync<int>(this, -1);

        // scale 1 and no texture = no detail layer
        DetailTextureScale = new Sync<float2>(this, float2.One);
        DetailTextureOffset = new Sync<float2>(this, float2.Zero);
        DetailAlbedoTexture = new AssetRef<TextureAsset>(this);
        DetailNormalMap = new AssetRef<TextureAsset>(this);
        DetailNormalScale = new Sync<float>(this, 1.0f);

        HeightMap = new AssetRef<TextureAsset>(this);
        HeightScale = new Sync<float>(this, 0.02f);

        OffsetFactor = new Sync<float>(this, 0f);
        OffsetUnits = new Sync<float>(this, 0f);

        AlbedoUV = new Sync<TextureUVChannel>(this, TextureUVChannel.UV1);
        EmissiveUV = new Sync<TextureUVChannel>(this, TextureUVChannel.UV1);
    }

    public readonly Sync<TextureUVChannel> AlbedoUV;
    public readonly Sync<TextureUVChannel> EmissiveUV;

    private bool _generatedVariant;

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        asset.SetBlendMode(BlendMode.Value);
        asset.SetCulling(Culling.Value);
        _generatedVariant = MaterialVariantSource.Apply(asset,
            MaterialVariantSource.Metallic(BlendMode.Value, Culling.Value, OffsetFactor.Value != 0f || OffsetUnits.Value != 0f),
            MaterialVariantSource.MetallicFile(BlendMode.Value, Culling.Value), _generatedVariant);
        asset.SetFloat("AlphaCutoff", AlphaCutoff.Value);
        asset.SetFloat("RenderQueue", RenderQueue.Value);

        asset.SetFloat2("TextureScale", TextureScale.Value);
        asset.SetFloat2("TextureOffset", TextureOffset.Value);
        asset.SetInt("albedo_uv", (int)AlbedoUV.Value);
        asset.SetInt("emissive_uv", (int)EmissiveUV.Value);

        asset.SetColor("AlbedoColor", AlbedoColor.Value);
        asset.SetTexture("AlbedoTexture", AlbedoTexture.Asset);

        asset.SetFloat("Metallic", Metallic.Value);
        asset.SetFloat("Smoothness", Smoothness.Value);
        asset.SetTexture("MetallicMap", MetallicMap.Asset);
        asset.SetBool("SlidersScaleMap", SlidersScaleMap.Value);

        asset.SetTexture("NormalMap", NormalMap.Asset);
        asset.SetFloat("NormalScale", NormalScale.Value);

        asset.SetColor("EmissiveColor", EmissiveColor.Value);
        asset.SetTexture("EmissiveMap", EmissiveMap.Asset);

        asset.SetTexture("OcclusionMap", OcclusionMap.Asset);

        asset.SetFloat2("DetailTextureScale", DetailTextureScale.Value);
        asset.SetFloat2("DetailTextureOffset", DetailTextureOffset.Value);
        asset.SetTexture("DetailAlbedoTexture", DetailAlbedoTexture.Asset);
        asset.SetTexture("DetailNormalMap", DetailNormalMap.Asset);
        asset.SetFloat("DetailNormalScale", DetailNormalScale.Value);

        asset.SetTexture("HeightMap", HeightMap.Asset);
        asset.SetFloat("HeightScale", HeightScale.Value);

        asset.SetFloat("OffsetFactor", OffsetFactor.Value);
        asset.SetFloat("OffsetUnits", OffsetUnits.Value);
    }
}
