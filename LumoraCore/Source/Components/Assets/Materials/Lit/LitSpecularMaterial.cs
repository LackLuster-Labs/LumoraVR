// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

[ComponentCategory("Assets/Materials/PBS")]
public class LitSpecularMaterial : MaterialProvider, ICommonMaterial
{
    [OldName("TextureScale")]
    public readonly Sync<float2> Tiling;
    [OldName("TextureOffset")]
    public readonly Sync<float2> TilingOffset;

    [OldName("AlbedoColor")]
    public readonly Sync<colorHDR> BaseColor;
    [OldName("AlbedoTexture")]
    public readonly AssetRef<TextureAsset> BaseTexture;

    // smoothness lives in the alpha of SpecularColor, imported material data has no way to fill a separate field
    public readonly Sync<colorHDR> SpecularColor;
    [OldName("SpecularMap")]
    public readonly AssetRef<TextureAsset> SpecularTexture;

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
    public readonly Sync<int> RenderQueue;

    // neutral detail albedo is mid grey cos it doubles, so grey leaves the base alone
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

    // height map in green, leans the UV by view angle so relief keeps its depth
    [OldName("HeightMap")]
    public readonly AssetRef<TextureAsset> HeightTexture;
    [OldName("HeightScale")]
    public readonly Sync<float> HeightStrength;

    // depth bias, negative toward the camera, positive away, depth only
    [OldName("OffsetFactor")]
    public readonly Sync<float> DepthOffsetSlope;
    [OldName("OffsetUnits")]
    public readonly Sync<float> DepthOffsetUnits;

    // last update swapped the shipped file for a generated shader
    private bool _generatedVariant;

    protected override MaterialType MaterialType => MaterialType.LitSpecular;

    public float Smoothness
    {
        get => SpecularColor.Value.a;
        set
        {
            var c = SpecularColor.Value;
            SpecularColor.Value = new colorHDR(c.r, c.g, c.b, value);
        }
    }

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

    public LitSpecularMaterial()
    {
        Tiling = new Sync<float2>(this, float2.One);
        TilingOffset = new Sync<float2>(this, float2.Zero);

        BaseColor = new Sync<colorHDR>(this, colorHDR.White);
        BaseTexture = new AssetRef<TextureAsset>(this);

        SpecularColor = new Sync<colorHDR>(this, new colorHDR(0.5f, 0.5f, 0.5f, 0.5f));
        SpecularTexture = new AssetRef<TextureAsset>(this);

        NormalTexture = new AssetRef<TextureAsset>(this);
        NormalStrength = new Sync<float>(this, 1.0f);

        GlowColor = new Sync<colorHDR>(this, colorHDR.Black);
        GlowTexture = new AssetRef<TextureAsset>(this);

        OcclusionTexture = new AssetRef<TextureAsset>(this);

        BlendMode = new Sync<BlendMode>(this, Assets.BlendMode.Opaque);
        AlphaCutoff = new Sync<float>(this, 0.5f);
        Culling = new Sync<Culling>(this, Assets.Culling.Back);
        RenderQueue = new Sync<int>(this, -1);

        // scale 1 and no texture = no detail layer, no height map = no parallax, zero = no bias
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

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        asset.SetBlendMode(BlendMode.Value);
        asset.SetCulling(Culling.Value);
        _generatedVariant = MaterialVariantSource.Apply(asset,
            MaterialVariantSource.Specular(Culling.Value, BlendMode.Value, DepthOffsetSlope.Value != 0f || DepthOffsetUnits.Value != 0f),
            MaterialVariantSource.SpecularFile(Culling.Value, BlendMode.Value), _generatedVariant);
        asset.SetFloat("AlphaCutoff", AlphaCutoff.Value);
        asset.SetFloat("RenderQueue", RenderQueue.Value);

        asset.SetFloat2("TextureScale", Tiling.Value);
        asset.SetFloat2("TextureOffset", TilingOffset.Value);
        asset.SetInt("albedo_uv", (int)BaseUV.Value);
        asset.SetInt("emissive_uv", (int)GlowUV.Value);

        asset.SetColor("AlbedoColor", BaseColor.Value);
        asset.SetTexture("AlbedoTexture", BaseTexture.Asset);

        asset.SetColor("SpecularColor", SpecularColor.Value);
        asset.SetTexture("SpecularMap", SpecularTexture.Asset);
        asset.SetBool("UseSpecularMap", SpecularTexture.Asset != null);

        asset.SetTexture("NormalMap", NormalTexture.Asset);
        asset.SetBool("UseNormalMap", NormalTexture.Asset != null);
        asset.SetFloat("NormalScale", NormalStrength.Value);

        asset.SetColor("EmissiveColor", GlowColor.Value);
        asset.SetTexture("EmissiveMap", GlowTexture.Asset);
        asset.SetBool("UseEmissiveMap", GlowTexture.Asset != null);

        asset.SetTexture("OcclusionMap", OcclusionTexture.Asset);
        asset.SetBool("UseOcclusionMap", OcclusionTexture.Asset != null);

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
