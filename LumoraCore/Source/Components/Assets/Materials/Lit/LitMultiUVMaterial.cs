// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

[ComponentCategory("Assets/Materials/PBS")]
public class LitMultiUVMaterial : MaterialProvider, ICommonMaterial
{
    [Group("Base")]
    [OldName("AlbedoColor")]
    public readonly Sync<colorHDR> BaseColor;

    [Group("Base")]
    [OldName("AlbedoTexture")]
    public readonly AssetRef<TextureAsset> BaseTexture;

    [Group("Base")]
    [OldName("AlbedoScale")]
    public readonly Sync<float2> BaseTiling;

    [Group("Base")]
    [OldName("AlbedoOffset")]
    public readonly Sync<float2> BaseTilingOffset;

    [Group("Base")]
    [OldName("AlbedoUV")]
    public readonly Sync<TextureUVChannel> BaseUV;

    [Group("Base")]
    [OldName("SecondaryAlbedoTexture")]
    public readonly AssetRef<TextureAsset> SecondBaseTexture;

    [Group("Base")]
    [OldName("SecondaryAlbedoScale")]
    public readonly Sync<float2> SecondBaseTiling;

    [Group("Base")]
    [OldName("SecondaryAlbedoOffset")]
    public readonly Sync<float2> SecondBaseTilingOffset;

    [Group("Base")]
    [OldName("SecondaryAlbedoUV")]
    public readonly Sync<TextureUVChannel> SecondBaseUV;

    [Group("Surface")]
    public readonly Sync<LitWorkflow> Workflow;

    [Group("Surface")]
    [OldName("NormalMap")]
    public readonly AssetRef<TextureAsset> NormalTexture;

    [Group("Surface")]
    [Range(0f, 4f, "0.00")]
    [OldName("NormalScale")]
    public readonly Sync<float> NormalStrength;

    [Group("Surface")]
    [OldName("NormalMapScale")]
    public readonly Sync<float2> NormalTiling;

    [Group("Surface")]
    [OldName("NormalMapOffset")]
    public readonly Sync<float2> NormalTilingOffset;

    [Group("Surface")]
    [OldName("NormalMapUV")]
    public readonly Sync<TextureUVChannel> NormalUV;

    // red channel only
    [Group("Surface")]
    [OldName("OcclusionMap")]
    public readonly AssetRef<TextureAsset> OcclusionTexture;

    [Group("Surface")]
    [OldName("OcclusionMapScale")]
    public readonly Sync<float2> OcclusionTiling;

    [Group("Surface")]
    [OldName("OcclusionMapOffset")]
    public readonly Sync<float2> OcclusionTilingOffset;

    [Group("Surface")]
    [OldName("OcclusionMapUV")]
    public readonly Sync<TextureUVChannel> OcclusionUV;

    [Group("Metallic")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> Metallic;

    [Group("Metallic")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> Smoothness;

    [Group("Metallic")]
    [OldName("MetallicMap")]
    public readonly AssetRef<TextureAsset> MetallicTexture;

    [Group("Metallic")]
    [OldName("MetallicMapScale")]
    public readonly Sync<float2> MetallicTiling;

    [Group("Metallic")]
    [OldName("MetallicMapOffset")]
    public readonly Sync<float2> MetallicTilingOffset;

    [Group("Metallic")]
    [OldName("MetallicMapUV")]
    public readonly Sync<TextureUVChannel> MetallicUV;

    [Group("Specular")]
    public readonly Sync<colorHDR> SpecularColor;

    [Group("Specular")]
    [OldName("SpecularMap")]
    public readonly AssetRef<TextureAsset> SpecularTexture;

    [Group("Specular")]
    [OldName("SpecularMapScale")]
    public readonly Sync<float2> SpecularTiling;

    [Group("Specular")]
    [OldName("SpecularMapOffset")]
    public readonly Sync<float2> SpecularTilingOffset;

    [Group("Specular")]
    [OldName("SpecularMapUV")]
    public readonly Sync<TextureUVChannel> SpecularUV;

    [Group("Glow")]
    [OldName("EmissiveColor")]
    public readonly Sync<colorHDR> GlowColor;

    [Group("Glow")]
    [OldName("EmissiveMap")]
    public readonly AssetRef<TextureAsset> GlowTexture;

    [Group("Glow")]
    [OldName("EmissionMapScale")]
    public readonly Sync<float2> GlowTiling;

    [Group("Glow")]
    [OldName("EmissionMapOffset")]
    public readonly Sync<float2> GlowTilingOffset;

    [Group("Glow")]
    [OldName("EmissionMapUV")]
    public readonly Sync<TextureUVChannel> GlowUV;

    [Group("Glow")]
    [OldName("SecondaryEmissiveColor")]
    public readonly Sync<colorHDR> SecondGlowColor;

    [Group("Glow")]
    [OldName("SecondaryEmissiveMap")]
    public readonly AssetRef<TextureAsset> SecondGlowTexture;

    [Group("Glow")]
    [OldName("SecondaryEmissionMapScale")]
    public readonly Sync<float2> SecondGlowTiling;

    [Group("Glow")]
    [OldName("SecondaryEmissionMapOffset")]
    public readonly Sync<float2> SecondGlowTilingOffset;

    [Group("Glow")]
    [OldName("SecondaryEmissionMapUV")]
    public readonly Sync<TextureUVChannel> SecondGlowUV;

    [Group("Rendering")]
    public readonly Sync<AlphaHandling> AlphaHandling;

    [Group("Rendering")]
    [Range(0f, 1f, "0.00")]
    [OldName("AlphaClip")]
    public readonly Sync<float> AlphaCutoff;

    [Group("Rendering")]
    public readonly Sync<Culling> Culling;

    [Group("Rendering")]
    [OldName("OffsetFactor")]
    public readonly Sync<float> DepthOffsetSlope;

    [Group("Rendering")]
    [OldName("OffsetUnits")]
    public readonly Sync<float> DepthOffsetUnits;

    [Group("Rendering")]
    public readonly Sync<int> RenderQueue;

    private LitSurfaceVariant _variant;
    private string? _source;

    protected override MaterialType MaterialType => MaterialType.NamedShader;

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

    public LitMultiUVMaterial()
    {
        BaseColor = new Sync<colorHDR>(this, colorHDR.White);
        BaseTexture = new AssetRef<TextureAsset>(this);
        BaseTiling = new Sync<float2>(this, float2.One);
        BaseTilingOffset = new Sync<float2>(this, float2.Zero);
        BaseUV = new Sync<TextureUVChannel>(this, TextureUVChannel.UV1);
        SecondBaseTexture = new AssetRef<TextureAsset>(this);
        SecondBaseTiling = new Sync<float2>(this, float2.One);
        SecondBaseTilingOffset = new Sync<float2>(this, float2.Zero);
        SecondBaseUV = new Sync<TextureUVChannel>(this, TextureUVChannel.UV1);

        Workflow = new Sync<LitWorkflow>(this, LitWorkflow.Metallic);
        NormalTexture = new AssetRef<TextureAsset>(this);
        NormalStrength = new Sync<float>(this, 1f);
        NormalTiling = new Sync<float2>(this, float2.One);
        NormalTilingOffset = new Sync<float2>(this, float2.Zero);
        NormalUV = new Sync<TextureUVChannel>(this, TextureUVChannel.UV1);
        OcclusionTexture = new AssetRef<TextureAsset>(this);
        OcclusionTiling = new Sync<float2>(this, float2.One);
        OcclusionTilingOffset = new Sync<float2>(this, float2.Zero);
        OcclusionUV = new Sync<TextureUVChannel>(this, TextureUVChannel.UV1);

        Metallic = new Sync<float>(this, 0f);
        Smoothness = new Sync<float>(this, 0.25f);
        MetallicTexture = new AssetRef<TextureAsset>(this);
        MetallicTiling = new Sync<float2>(this, float2.One);
        MetallicTilingOffset = new Sync<float2>(this, float2.Zero);
        MetallicUV = new Sync<TextureUVChannel>(this, TextureUVChannel.UV1);

        SpecularColor = new Sync<colorHDR>(this, new colorHDR(0.2f, 0.2f, 0.2f, 0.25f));
        SpecularTexture = new AssetRef<TextureAsset>(this);
        SpecularTiling = new Sync<float2>(this, float2.One);
        SpecularTilingOffset = new Sync<float2>(this, float2.Zero);
        SpecularUV = new Sync<TextureUVChannel>(this, TextureUVChannel.UV1);

        GlowColor = new Sync<colorHDR>(this, colorHDR.Black);
        GlowTexture = new AssetRef<TextureAsset>(this);
        GlowTiling = new Sync<float2>(this, float2.One);
        GlowTilingOffset = new Sync<float2>(this, float2.Zero);
        GlowUV = new Sync<TextureUVChannel>(this, TextureUVChannel.UV1);
        SecondGlowColor = new Sync<colorHDR>(this, colorHDR.Black);
        SecondGlowTexture = new AssetRef<TextureAsset>(this);
        SecondGlowTiling = new Sync<float2>(this, float2.One);
        SecondGlowTilingOffset = new Sync<float2>(this, float2.Zero);
        SecondGlowUV = new Sync<TextureUVChannel>(this, TextureUVChannel.UV1);

        AlphaHandling = new Sync<AlphaHandling>(this, Assets.AlphaHandling.Opaque);
        AlphaCutoff = new Sync<float>(this, 0.5f);
        Culling = new Sync<Culling>(this, Assets.Culling.Back);
        DepthOffsetSlope = new Sync<float>(this, 0f);
        DepthOffsetUnits = new Sync<float>(this, 0f);
        RenderQueue = new Sync<int>(this, -1);
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        bool specular = Workflow.Value == LitWorkflow.Specular;
        var variant = new LitSurfaceVariant("PBS_MultiUV_Core", specular, LitSurfaceSource.BlendFor(AlphaHandling.Value),
            Assets.ZWrite.Auto, Assets.ZTest.LessOrEqual, Culling.Value, DepthOffsetSlope.Value != 0f || DepthOffsetUnits.Value != 0f,
            LitSurfaceFeatures.None);
        if (_source == null || variant != _variant)
        {
            _variant = variant;
            _source = LitSurfaceSource.Build(variant);
        }
        asset.SetCustomShaderSource(_source);
        asset.SetFloat("RenderQueue", RenderQueue.Value);
        asset.SetFloat("AlphaClip", AlphaCutoff.Value);
        asset.SetFloat("OffsetFactor", DepthOffsetSlope.Value);
        asset.SetFloat("OffsetUnits", DepthOffsetUnits.Value);

        // UV set names go in lowercase, a capital in "UV" splits into u_v on the way to the uniform, ffs
        asset.SetColor("AlbedoColor", BaseColor.Value);
        asset.SetTexture("AlbedoTexture", BaseTexture.Asset);
        asset.SetFloat2("AlbedoScale", BaseTiling.Value);
        asset.SetFloat2("AlbedoOffset", BaseTilingOffset.Value);
        asset.SetInt("albedo_uv", (int)BaseUV.Value);
        asset.SetTexture("SecondaryAlbedoTexture", SecondBaseTexture.Asset);
        asset.SetFloat2("SecondaryAlbedoScale", SecondBaseTiling.Value);
        asset.SetFloat2("SecondaryAlbedoOffset", SecondBaseTilingOffset.Value);
        asset.SetInt("secondary_albedo_uv", (int)SecondBaseUV.Value);

        asset.SetTexture("NormalMap", NormalTexture.Asset);
        asset.SetFloat("NormalScale", NormalStrength.Value);
        asset.SetFloat2("NormalMapScale", NormalTiling.Value);
        asset.SetFloat2("NormalMapOffset", NormalTilingOffset.Value);
        asset.SetInt("normal_map_uv", (int)NormalUV.Value);
        asset.SetTexture("OcclusionMap", OcclusionTexture.Asset);
        asset.SetFloat2("OcclusionMapScale", OcclusionTiling.Value);
        asset.SetFloat2("OcclusionMapOffset", OcclusionTilingOffset.Value);
        asset.SetInt("occlusion_map_uv", (int)OcclusionUV.Value);

        if (specular)
        {
            asset.SetColor("SpecularColor", SpecularColor.Value);
            asset.SetTexture("SpecularMap", SpecularTexture.Asset);
            asset.SetFloat2("SpecularMapScale", SpecularTiling.Value);
            asset.SetFloat2("SpecularMapOffset", SpecularTilingOffset.Value);
            asset.SetInt("specular_map_uv", (int)SpecularUV.Value);
        }
        else
        {
            asset.SetFloat("Metallic", Metallic.Value);
            asset.SetFloat("Smoothness", Smoothness.Value);
            asset.SetTexture("MetallicMap", MetallicTexture.Asset);
            asset.SetFloat2("MetallicMapScale", MetallicTiling.Value);
            asset.SetFloat2("MetallicMapOffset", MetallicTilingOffset.Value);
            asset.SetInt("metallic_map_uv", (int)MetallicUV.Value);
        }

        asset.SetColor("EmissiveColor", GlowColor.Value);
        asset.SetTexture("EmissiveMap", GlowTexture.Asset);
        asset.SetFloat2("EmissionMapScale", GlowTiling.Value);
        asset.SetFloat2("EmissionMapOffset", GlowTilingOffset.Value);
        asset.SetInt("emission_map_uv", (int)GlowUV.Value);
        asset.SetColor("SecondaryEmissiveColor", SecondGlowColor.Value);
        asset.SetTexture("SecondaryEmissiveMap", SecondGlowTexture.Asset);
        asset.SetFloat2("SecondaryEmissionMapScale", SecondGlowTiling.Value);
        asset.SetFloat2("SecondaryEmissionMapOffset", SecondGlowTilingOffset.Value);
        asset.SetInt("secondary_emission_map_uv", (int)SecondGlowUV.Value);
    }
}
