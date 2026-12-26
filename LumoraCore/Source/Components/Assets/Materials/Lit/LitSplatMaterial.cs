// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

// PackedHeightTexture = height per layer in RGBA, normals two layers to a texture in xy and zw
// MetallicTexture01 = layer 0 in RG, layer 1 in BA, PackedGlowTexture takes over from the four GlowTextures - xlinka
[ComponentCategory("Assets/Materials/PBS")]
public class LitSplatMaterial : MaterialProvider, ICommonMaterial
{
    [Group("Splat")]
    [OldName("ColorMap")]
    public readonly AssetRef<TextureAsset> SplatTexture;

    [Group("Splat")]
    [OldName("ColorMapScale")]
    public readonly Sync<float2> SplatTiling;

    [Group("Splat")]
    [OldName("ColorMapOffset")]
    public readonly Sync<float2> SplatTilingOffset;

    [Group("Splat")]
    [OldName("PackedHeightMap")]
    public readonly AssetRef<TextureAsset> PackedHeightTexture;

    [Group("Splat")]
    [Range(0f, 1f, "0.000")]
    [OldName("HeightTransitionRange")]
    public readonly Sync<float> HeightBlendRange;

    [Group("Surface")]
    public readonly Sync<LitWorkflow> Workflow;

    [Group("Surface")]
    [OldName("TextureScale")]
    public readonly Sync<float2> Tiling;

    [Group("Surface")]
    [OldName("TextureOffset")]
    public readonly Sync<float2> TilingOffset;

    [Group("Surface")]
    [OldName("PackedNormalMap01")]
    public readonly AssetRef<TextureAsset> PackedNormalTexture01;

    [Group("Surface")]
    [OldName("PackedNormalMap23")]
    public readonly AssetRef<TextureAsset> PackedNormalTexture23;

    [Group("Surface")]
    [OldName("PackedEmissionMap")]
    public readonly AssetRef<TextureAsset> PackedGlowTexture;

    [Group("Metallic")]
    [OldName("MetallicMap01")]
    public readonly AssetRef<TextureAsset> MetallicTexture01;

    [Group("Metallic")]
    [OldName("MetallicMap23")]
    public readonly AssetRef<TextureAsset> MetallicTexture23;

    [Group("Layer 0")]
    [OldName("AlbedoColor0")]
    public readonly Sync<colorHDR> BaseColor0;

    [Group("Layer 0")]
    [OldName("AlbedoTexture0")]
    public readonly AssetRef<TextureAsset> BaseTexture0;

    [Group("Layer 0")]
    [OldName("EmissiveColor0")]
    public readonly Sync<colorHDR> GlowColor0;

    [Group("Layer 0")]
    [OldName("EmissiveMap0")]
    public readonly AssetRef<TextureAsset> GlowTexture0;

    [Group("Layer 0")]
    [Range(0f, 4f, "0.00")]
    [OldName("NormalScale0")]
    public readonly Sync<float> NormalStrength0;

    [Group("Layer 0")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> Metallic0;

    [Group("Layer 0")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> Smoothness0;

    [Group("Layer 0")]
    public readonly Sync<colorHDR> SpecularColor0;

    [Group("Layer 0")]
    [OldName("SpecularMap0")]
    public readonly AssetRef<TextureAsset> SpecularTexture0;

    [Group("Layer 1")]
    [OldName("AlbedoColor1")]
    public readonly Sync<colorHDR> BaseColor1;

    [Group("Layer 1")]
    [OldName("AlbedoTexture1")]
    public readonly AssetRef<TextureAsset> BaseTexture1;

    [Group("Layer 1")]
    [OldName("EmissiveColor1")]
    public readonly Sync<colorHDR> GlowColor1;

    [Group("Layer 1")]
    [OldName("EmissiveMap1")]
    public readonly AssetRef<TextureAsset> GlowTexture1;

    [Group("Layer 1")]
    [Range(0f, 4f, "0.00")]
    [OldName("NormalScale1")]
    public readonly Sync<float> NormalStrength1;

    [Group("Layer 1")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> Metallic1;

    [Group("Layer 1")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> Smoothness1;

    [Group("Layer 1")]
    public readonly Sync<colorHDR> SpecularColor1;

    [Group("Layer 1")]
    [OldName("SpecularMap1")]
    public readonly AssetRef<TextureAsset> SpecularTexture1;

    [Group("Layer 2")]
    [OldName("AlbedoColor2")]
    public readonly Sync<colorHDR> BaseColor2;

    [Group("Layer 2")]
    [OldName("AlbedoTexture2")]
    public readonly AssetRef<TextureAsset> BaseTexture2;

    [Group("Layer 2")]
    [OldName("EmissiveColor2")]
    public readonly Sync<colorHDR> GlowColor2;

    [Group("Layer 2")]
    [OldName("EmissiveMap2")]
    public readonly AssetRef<TextureAsset> GlowTexture2;

    [Group("Layer 2")]
    [Range(0f, 4f, "0.00")]
    [OldName("NormalScale2")]
    public readonly Sync<float> NormalStrength2;

    [Group("Layer 2")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> Metallic2;

    [Group("Layer 2")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> Smoothness2;

    [Group("Layer 2")]
    public readonly Sync<colorHDR> SpecularColor2;

    [Group("Layer 2")]
    [OldName("SpecularMap2")]
    public readonly AssetRef<TextureAsset> SpecularTexture2;

    [Group("Layer 3")]
    [OldName("AlbedoColor3")]
    public readonly Sync<colorHDR> BaseColor3;

    [Group("Layer 3")]
    [OldName("AlbedoTexture3")]
    public readonly AssetRef<TextureAsset> BaseTexture3;

    [Group("Layer 3")]
    [OldName("EmissiveColor3")]
    public readonly Sync<colorHDR> GlowColor3;

    [Group("Layer 3")]
    [OldName("EmissiveMap3")]
    public readonly AssetRef<TextureAsset> GlowTexture3;

    [Group("Layer 3")]
    [Range(0f, 4f, "0.00")]
    [OldName("NormalScale3")]
    public readonly Sync<float> NormalStrength3;

    [Group("Layer 3")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> Metallic3;

    [Group("Layer 3")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> Smoothness3;

    [Group("Layer 3")]
    public readonly Sync<colorHDR> SpecularColor3;

    [Group("Layer 3")]
    [OldName("SpecularMap3")]
    public readonly AssetRef<TextureAsset> SpecularTexture3;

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
        get => BaseColor0.Value;
        set => BaseColor0.Value = value;
    }

    public IAssetProvider<TextureAsset> MainTexture
    {
        get => BaseTexture0.Target;
        set => BaseTexture0.Target = value;
    }

    public LitSplatMaterial()
    {
        SplatTexture = new AssetRef<TextureAsset>(this);
        SplatTiling = new Sync<float2>(this, float2.One);
        SplatTilingOffset = new Sync<float2>(this, float2.Zero);
        PackedHeightTexture = new AssetRef<TextureAsset>(this);
        HeightBlendRange = new Sync<float>(this, 0.05f);

        Workflow = new Sync<LitWorkflow>(this, LitWorkflow.Metallic);
        Tiling = new Sync<float2>(this, float2.One);
        TilingOffset = new Sync<float2>(this, float2.Zero);
        PackedNormalTexture01 = new AssetRef<TextureAsset>(this);
        PackedNormalTexture23 = new AssetRef<TextureAsset>(this);
        PackedGlowTexture = new AssetRef<TextureAsset>(this);
        MetallicTexture01 = new AssetRef<TextureAsset>(this);
        MetallicTexture23 = new AssetRef<TextureAsset>(this);

        var specular = new colorHDR(0.2f, 0.2f, 0.2f, 0.25f);
        BaseColor0 = new Sync<colorHDR>(this, colorHDR.White);
        BaseTexture0 = new AssetRef<TextureAsset>(this);
        GlowColor0 = new Sync<colorHDR>(this, colorHDR.Black);
        GlowTexture0 = new AssetRef<TextureAsset>(this);
        NormalStrength0 = new Sync<float>(this, 1f);
        Metallic0 = new Sync<float>(this, 0f);
        Smoothness0 = new Sync<float>(this, 0.25f);
        SpecularColor0 = new Sync<colorHDR>(this, specular);
        SpecularTexture0 = new AssetRef<TextureAsset>(this);

        BaseColor1 = new Sync<colorHDR>(this, colorHDR.White);
        BaseTexture1 = new AssetRef<TextureAsset>(this);
        GlowColor1 = new Sync<colorHDR>(this, colorHDR.Black);
        GlowTexture1 = new AssetRef<TextureAsset>(this);
        NormalStrength1 = new Sync<float>(this, 1f);
        Metallic1 = new Sync<float>(this, 0f);
        Smoothness1 = new Sync<float>(this, 0.25f);
        SpecularColor1 = new Sync<colorHDR>(this, specular);
        SpecularTexture1 = new AssetRef<TextureAsset>(this);

        BaseColor2 = new Sync<colorHDR>(this, colorHDR.White);
        BaseTexture2 = new AssetRef<TextureAsset>(this);
        GlowColor2 = new Sync<colorHDR>(this, colorHDR.Black);
        GlowTexture2 = new AssetRef<TextureAsset>(this);
        NormalStrength2 = new Sync<float>(this, 1f);
        Metallic2 = new Sync<float>(this, 0f);
        Smoothness2 = new Sync<float>(this, 0.25f);
        SpecularColor2 = new Sync<colorHDR>(this, specular);
        SpecularTexture2 = new AssetRef<TextureAsset>(this);

        BaseColor3 = new Sync<colorHDR>(this, colorHDR.White);
        BaseTexture3 = new AssetRef<TextureAsset>(this);
        GlowColor3 = new Sync<colorHDR>(this, colorHDR.Black);
        GlowTexture3 = new AssetRef<TextureAsset>(this);
        NormalStrength3 = new Sync<float>(this, 1f);
        Metallic3 = new Sync<float>(this, 0f);
        Smoothness3 = new Sync<float>(this, 0.25f);
        SpecularColor3 = new Sync<colorHDR>(this, specular);
        SpecularTexture3 = new AssetRef<TextureAsset>(this);

        Culling = new Sync<Culling>(this, Assets.Culling.Back);
        DepthOffsetSlope = new Sync<float>(this, 0f);
        DepthOffsetUnits = new Sync<float>(this, 0f);
        RenderQueue = new Sync<int>(this, -1);
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        bool specular = Workflow.Value == LitWorkflow.Specular;
        var variant = new LitSurfaceVariant("PBS_Splat_Core", specular, BlendMode.Opaque, ZWrite.Auto, ZTest.LessOrEqual,
            Culling.Value, DepthOffsetSlope.Value != 0f || DepthOffsetUnits.Value != 0f, LitSurfaceFeatures.None);
        if (_source == null || variant != _variant)
        {
            _variant = variant;
            _source = LitSurfaceSource.Build(variant);
        }
        asset.SetCustomShaderSource(_source);
        asset.SetFloat("RenderQueue", RenderQueue.Value);
        asset.SetFloat("OffsetFactor", DepthOffsetSlope.Value);
        asset.SetFloat("OffsetUnits", DepthOffsetUnits.Value);

        asset.SetTexture("ColorMap", SplatTexture.Asset);
        asset.SetFloat2("ColorMapScale", SplatTiling.Value);
        asset.SetFloat2("ColorMapOffset", SplatTilingOffset.Value);
        asset.SetTexture("PackedHeightMap", PackedHeightTexture.Asset);
        asset.SetFloat("HeightTransitionRange", HeightBlendRange.Value);
        asset.SetFloat2("TextureScale", Tiling.Value);
        asset.SetFloat2("TextureOffset", TilingOffset.Value);

        asset.SetColor("AlbedoColor0", BaseColor0.Value);
        asset.SetColor("AlbedoColor1", BaseColor1.Value);
        asset.SetColor("AlbedoColor2", BaseColor2.Value);
        asset.SetColor("AlbedoColor3", BaseColor3.Value);
        asset.SetTexture("AlbedoTexture0", BaseTexture0.Asset);
        asset.SetTexture("AlbedoTexture1", BaseTexture1.Asset);
        asset.SetTexture("AlbedoTexture2", BaseTexture2.Asset);
        asset.SetTexture("AlbedoTexture3", BaseTexture3.Asset);

        asset.SetColor("EmissiveColor0", GlowColor0.Value);
        asset.SetColor("EmissiveColor1", GlowColor1.Value);
        asset.SetColor("EmissiveColor2", GlowColor2.Value);
        asset.SetColor("EmissiveColor3", GlowColor3.Value);
        asset.SetTexture("EmissiveMap0", GlowTexture0.Asset);
        asset.SetTexture("EmissiveMap1", GlowTexture1.Asset);
        asset.SetTexture("EmissiveMap2", GlowTexture2.Asset);
        asset.SetTexture("EmissiveMap3", GlowTexture3.Asset);
        asset.SetTexture("PackedEmissionMap", PackedGlowTexture.Asset);

        asset.SetTexture("PackedNormalMap01", PackedNormalTexture01.Asset);
        asset.SetTexture("PackedNormalMap23", PackedNormalTexture23.Asset);
        asset.SetFloat("NormalScale0", NormalStrength0.Value);
        asset.SetFloat("NormalScale1", NormalStrength1.Value);
        asset.SetFloat("NormalScale2", NormalStrength2.Value);
        asset.SetFloat("NormalScale3", NormalStrength3.Value);

        if (specular)
        {
            asset.SetColor("SpecularColor0", SpecularColor0.Value);
            asset.SetColor("SpecularColor1", SpecularColor1.Value);
            asset.SetColor("SpecularColor2", SpecularColor2.Value);
            asset.SetColor("SpecularColor3", SpecularColor3.Value);
            asset.SetTexture("SpecularMap0", SpecularTexture0.Asset);
            asset.SetTexture("SpecularMap1", SpecularTexture1.Asset);
            asset.SetTexture("SpecularMap2", SpecularTexture2.Asset);
            asset.SetTexture("SpecularMap3", SpecularTexture3.Asset);
        }
        else
        {
            // one vector per quantity, one layer per lane
            asset.SetFloat4("Metallic", new float4(Metallic0.Value, Metallic1.Value, Metallic2.Value, Metallic3.Value));
            asset.SetFloat4("Smoothness", new float4(Smoothness0.Value, Smoothness1.Value, Smoothness2.Value, Smoothness3.Value));
            asset.SetTexture("MetallicMap01", MetallicTexture01.Asset);
            asset.SetTexture("MetallicMap23", MetallicTexture23.Asset);
        }
    }
}
