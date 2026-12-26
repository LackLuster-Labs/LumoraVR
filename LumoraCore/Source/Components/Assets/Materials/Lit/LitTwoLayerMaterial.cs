// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

[ComponentCategory("Assets/Materials/PBS")]
public class LitTwoLayerMaterial : MaterialProvider, ICommonMaterial
{
    [Group("Blend")]
    [Range(0f, 1f, "0.00")]
    [OldName("Lerp")]
    public readonly Sync<float> Blend;

    [Group("Blend")]
    [OldName("LerpTexture")]
    public readonly AssetRef<TextureAsset> BlendTexture;

    [Group("Blend")]
    [OldName("LerpTextureScale")]
    public readonly Sync<float2> BlendTiling;

    [Group("Blend")]
    [OldName("LerpTextureOffset")]
    public readonly Sync<float2> BlendTilingOffset;

    [Group("Blend")]
    [OldName("MultiValue")]
    public readonly Sync<bool> MapsScaleValues;

    [Group("Surface")]
    public readonly Sync<LitWorkflow> Workflow;

    [Group("Layer A")]
    [OldName("AlbedoColor0")]
    public readonly Sync<colorHDR> BaseColorA;

    [Group("Layer A")]
    [OldName("AlbedoTexture0")]
    public readonly AssetRef<TextureAsset> BaseTextureA;

    [Group("Layer A")]
    [OldName("Texture0Scale")]
    public readonly Sync<float2> TilingA;

    [Group("Layer A")]
    [OldName("Texture0Offset")]
    public readonly Sync<float2> TilingOffsetA;

    [Group("Layer A")]
    [OldName("NormalMap0")]
    public readonly AssetRef<TextureAsset> NormalTextureA;

    [Group("Layer A")]
    [Range(0f, 4f, "0.00")]
    [OldName("NormalScale0")]
    public readonly Sync<float> NormalStrengthA;

    [Group("Layer A")]
    [OldName("OcclusionMap0")]
    public readonly AssetRef<TextureAsset> OcclusionTextureA;

    [Group("Layer A")]
    [OldName("EmissiveColor0")]
    public readonly Sync<colorHDR> GlowColorA;

    [Group("Layer A")]
    [OldName("EmissiveMap0")]
    public readonly AssetRef<TextureAsset> GlowTextureA;

    [Group("Layer A")]
    [Range(0f, 1f, "0.00")]
    [OldName("Metallic0")]
    public readonly Sync<float> MetallicA;

    [Group("Layer A")]
    [Range(0f, 1f, "0.00")]
    [OldName("Smoothness0")]
    public readonly Sync<float> SmoothnessA;

    [Group("Layer A")]
    [OldName("MetallicMap0")]
    public readonly AssetRef<TextureAsset> MetallicTextureA;

    [Group("Layer A")]
    [OldName("SpecularColor0")]
    public readonly Sync<colorHDR> SpecularColorA;

    [Group("Layer A")]
    [OldName("SpecularMap0")]
    public readonly AssetRef<TextureAsset> SpecularTextureA;

    [Group("Layer B")]
    [OldName("AlbedoColor1")]
    public readonly Sync<colorHDR> BaseColorB;

    [Group("Layer B")]
    [OldName("AlbedoTexture1")]
    public readonly AssetRef<TextureAsset> BaseTextureB;

    [Group("Layer B")]
    [OldName("Texture1Scale")]
    public readonly Sync<float2> TilingB;

    [Group("Layer B")]
    [OldName("Texture1Offset")]
    public readonly Sync<float2> TilingOffsetB;

    [Group("Layer B")]
    [OldName("NormalMap1")]
    public readonly AssetRef<TextureAsset> NormalTextureB;

    [Group("Layer B")]
    [Range(0f, 4f, "0.00")]
    [OldName("NormalScale1")]
    public readonly Sync<float> NormalStrengthB;

    [Group("Layer B")]
    [OldName("OcclusionMap1")]
    public readonly AssetRef<TextureAsset> OcclusionTextureB;

    [Group("Layer B")]
    [OldName("EmissiveColor1")]
    public readonly Sync<colorHDR> GlowColorB;

    [Group("Layer B")]
    [OldName("EmissiveMap1")]
    public readonly AssetRef<TextureAsset> GlowTextureB;

    [Group("Layer B")]
    [Range(0f, 1f, "0.00")]
    [OldName("Metallic1")]
    public readonly Sync<float> MetallicB;

    [Group("Layer B")]
    [Range(0f, 1f, "0.00")]
    [OldName("Smoothness1")]
    public readonly Sync<float> SmoothnessB;

    [Group("Layer B")]
    [OldName("MetallicMap1")]
    public readonly AssetRef<TextureAsset> MetallicTextureB;

    [Group("Layer B")]
    [OldName("SpecularColor1")]
    public readonly Sync<colorHDR> SpecularColorB;

    [Group("Layer B")]
    [OldName("SpecularMap1")]
    public readonly AssetRef<TextureAsset> SpecularTextureB;

    [Group("Rendering")]
    public readonly Sync<BlendMode> BlendMode;

    [Group("Rendering")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> AlphaCutoff;

    [Group("Rendering")]
    [OldName("ZWrite")]
    public readonly Sync<ZWrite> DepthWrite;

    [Group("Rendering")]
    [OldName("ZTest")]
    public readonly Sync<ZTest> DepthTest;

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
        get => BaseColorA.Value;
        set => BaseColorA.Value = value;
    }

    public IAssetProvider<TextureAsset> MainTexture
    {
        get => BaseTextureA.Target;
        set => BaseTextureA.Target = value;
    }

    public LitTwoLayerMaterial()
    {
        Blend = new Sync<float>(this, 0f);
        BlendTexture = new AssetRef<TextureAsset>(this);
        BlendTiling = new Sync<float2>(this, float2.One);
        BlendTilingOffset = new Sync<float2>(this, float2.Zero);
        MapsScaleValues = new Sync<bool>(this, true);
        Workflow = new Sync<LitWorkflow>(this, LitWorkflow.Metallic);

        BaseColorA = new Sync<colorHDR>(this, colorHDR.White);
        BaseTextureA = new AssetRef<TextureAsset>(this);
        TilingA = new Sync<float2>(this, float2.One);
        TilingOffsetA = new Sync<float2>(this, float2.Zero);
        NormalTextureA = new AssetRef<TextureAsset>(this);
        NormalStrengthA = new Sync<float>(this, 1f);
        OcclusionTextureA = new AssetRef<TextureAsset>(this);
        GlowColorA = new Sync<colorHDR>(this, colorHDR.Black);
        GlowTextureA = new AssetRef<TextureAsset>(this);
        MetallicA = new Sync<float>(this, 0f);
        SmoothnessA = new Sync<float>(this, 0.25f);
        MetallicTextureA = new AssetRef<TextureAsset>(this);
        SpecularColorA = new Sync<colorHDR>(this, new colorHDR(0.2f, 0.2f, 0.2f, 0.25f));
        SpecularTextureA = new AssetRef<TextureAsset>(this);

        BaseColorB = new Sync<colorHDR>(this, colorHDR.White);
        BaseTextureB = new AssetRef<TextureAsset>(this);
        TilingB = new Sync<float2>(this, float2.One);
        TilingOffsetB = new Sync<float2>(this, float2.Zero);
        NormalTextureB = new AssetRef<TextureAsset>(this);
        NormalStrengthB = new Sync<float>(this, 1f);
        OcclusionTextureB = new AssetRef<TextureAsset>(this);
        GlowColorB = new Sync<colorHDR>(this, colorHDR.Black);
        GlowTextureB = new AssetRef<TextureAsset>(this);
        MetallicB = new Sync<float>(this, 0f);
        SmoothnessB = new Sync<float>(this, 0.25f);
        MetallicTextureB = new AssetRef<TextureAsset>(this);
        SpecularColorB = new Sync<colorHDR>(this, new colorHDR(0.2f, 0.2f, 0.2f, 0.25f));
        SpecularTextureB = new AssetRef<TextureAsset>(this);

        BlendMode = new Sync<BlendMode>(this, Assets.BlendMode.Opaque);
        AlphaCutoff = new Sync<float>(this, 0.5f);
        DepthWrite = new Sync<ZWrite>(this, Assets.ZWrite.Auto);
        DepthTest = new Sync<ZTest>(this, Assets.ZTest.LessOrEqual);
        Culling = new Sync<Culling>(this, Assets.Culling.Back);
        DepthOffsetSlope = new Sync<float>(this, 0f);
        DepthOffsetUnits = new Sync<float>(this, 0f);
        RenderQueue = new Sync<int>(this, -1);
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        bool specular = Workflow.Value == LitWorkflow.Specular;
        var variant = new LitSurfaceVariant("PBS_TwoLayer_Core", specular, BlendMode.Value, DepthWrite.Value, DepthTest.Value,
            Culling.Value, DepthOffsetSlope.Value != 0f || DepthOffsetUnits.Value != 0f, LitSurfaceFeatures.None);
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

        // "lerp" alone reads as the shader op, so the uniform is LerpAmount
        asset.SetFloat("LerpAmount", Blend.Value);
        asset.SetTexture("LerpTexture", BlendTexture.Asset);
        asset.SetFloat2("LerpTextureScale", BlendTiling.Value);
        asset.SetFloat2("LerpTextureOffset", BlendTilingOffset.Value);
        asset.SetBool("MultiplyValues", MapsScaleValues.Value);

        asset.SetColor("AlbedoColor0", BaseColorA.Value);
        asset.SetTexture("AlbedoTexture0", BaseTextureA.Asset);
        asset.SetFloat2("Texture0Scale", TilingA.Value);
        asset.SetFloat2("Texture0Offset", TilingOffsetA.Value);
        asset.SetTexture("NormalMap0", NormalTextureA.Asset);
        asset.SetFloat("NormalScale0", NormalStrengthA.Value);
        asset.SetTexture("OcclusionMap0", OcclusionTextureA.Asset);
        asset.SetColor("EmissiveColor0", GlowColorA.Value);
        asset.SetTexture("EmissiveMap0", GlowTextureA.Asset);

        asset.SetColor("AlbedoColor1", BaseColorB.Value);
        asset.SetTexture("AlbedoTexture1", BaseTextureB.Asset);
        asset.SetFloat2("Texture1Scale", TilingB.Value);
        asset.SetFloat2("Texture1Offset", TilingOffsetB.Value);
        asset.SetTexture("NormalMap1", NormalTextureB.Asset);
        asset.SetFloat("NormalScale1", NormalStrengthB.Value);
        asset.SetTexture("OcclusionMap1", OcclusionTextureB.Asset);
        asset.SetColor("EmissiveColor1", GlowColorB.Value);
        asset.SetTexture("EmissiveMap1", GlowTextureB.Asset);

        if (specular)
        {
            asset.SetColor("SpecularColor0", SpecularColorA.Value);
            asset.SetTexture("SpecularMap0", SpecularTextureA.Asset);
            asset.SetColor("SpecularColor1", SpecularColorB.Value);
            asset.SetTexture("SpecularMap1", SpecularTextureB.Asset);
        }
        else
        {
            asset.SetFloat("Metallic0", MetallicA.Value);
            asset.SetFloat("Smoothness0", SmoothnessA.Value);
            asset.SetTexture("MetallicMap0", MetallicTextureA.Asset);
            asset.SetFloat("Metallic1", MetallicB.Value);
            asset.SetFloat("Smoothness1", SmoothnessB.Value);
            asset.SetTexture("MetallicMap1", MetallicTextureB.Asset);
        }
    }
}
