// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

public abstract class LitSurfaceBase : MaterialProvider, ICommonMaterial
{
    [Group("Base")]
    [OldName("AlbedoColor")]
    public readonly Sync<colorHDR> BaseColor;

    [Group("Base")]
    [OldName("AlbedoTexture")]
    public readonly AssetRef<TextureAsset> BaseTexture;

    [Group("Base")]
    [OldName("TextureScale")]
    public readonly Sync<float2> Tiling;

    [Group("Base")]
    [OldName("TextureOffset")]
    public readonly Sync<float2> TilingOffset;

    [Group("Surface")]
    public readonly Sync<LitWorkflow> Workflow;

    [Group("Surface")]
    [OldName("NormalMap")]
    public readonly AssetRef<TextureAsset> NormalTexture;

    [Group("Surface")]
    [Range(0f, 4f, "0.00")]
    [OldName("NormalScale")]
    public readonly Sync<float> NormalStrength;

    // red channel only
    [Group("Surface")]
    [OldName("OcclusionMap")]
    public readonly AssetRef<TextureAsset> OcclusionTexture;

    [Group("Metallic")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> Metallic;

    [Group("Metallic")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> Smoothness;

    [Group("Metallic")]
    [OldName("MetallicMap")]
    public readonly AssetRef<TextureAsset> MetallicTexture;

    [Group("Specular")]
    public readonly Sync<colorHDR> SpecularColor;

    [Group("Specular")]
    [OldName("SpecularMap")]
    public readonly AssetRef<TextureAsset> SpecularTexture;

    [Group("Glow")]
    [OldName("EmissiveColor")]
    public readonly Sync<colorHDR> GlowColor;

    [Group("Glow")]
    [OldName("EmissiveMap")]
    public readonly AssetRef<TextureAsset> GlowTexture;

    [Group("Rendering")]
    public readonly Sync<AlphaHandling> AlphaHandling;

    [Group("Rendering")]
    [Range(0f, 1f, "0.00")]
    [OldName("AlphaClip")]
    public readonly Sync<float> AlphaCutoff;

    [Group("Rendering")]
    public readonly Sync<Culling> Culling;

    // Auto writes depth when opaque, not when blended
    // On gives a blended surface its own depth pass first so its faces sort against each other
    [Group("Rendering")]
    [OldName("ZWrite")]
    public readonly Sync<ZWrite> DepthWrite;

    // depth bias, negative toward the camera, either one non zero puts the variant on biased depth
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
    private string _nextPass = string.Empty;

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

    protected LitSurfaceBase(Culling culling, AlphaHandling alpha)
    {
        BaseColor = new Sync<colorHDR>(this, colorHDR.White);
        BaseTexture = new AssetRef<TextureAsset>(this);
        Tiling = new Sync<float2>(this, float2.One);
        TilingOffset = new Sync<float2>(this, float2.Zero);

        Workflow = new Sync<LitWorkflow>(this, LitWorkflow.Metallic);
        NormalTexture = new AssetRef<TextureAsset>(this);
        NormalStrength = new Sync<float>(this, 1f);
        OcclusionTexture = new AssetRef<TextureAsset>(this);

        Metallic = new Sync<float>(this, 0f);
        Smoothness = new Sync<float>(this, 0.25f);
        MetallicTexture = new AssetRef<TextureAsset>(this);

        SpecularColor = new Sync<colorHDR>(this, new colorHDR(0.2f, 0.2f, 0.2f, 0.25f));
        SpecularTexture = new AssetRef<TextureAsset>(this);

        GlowColor = new Sync<colorHDR>(this, colorHDR.Black);
        GlowTexture = new AssetRef<TextureAsset>(this);

        AlphaHandling = new Sync<AlphaHandling>(this, alpha);
        AlphaCutoff = new Sync<float>(this, 0.5f);
        Culling = new Sync<Culling>(this, culling);
        DepthWrite = new Sync<ZWrite>(this, Assets.ZWrite.Auto);
        DepthOffsetSlope = new Sync<float>(this, 0f);
        DepthOffsetUnits = new Sync<float>(this, 0f);
        RenderQueue = new Sync<int>(this, -1);
    }

    protected abstract LitSurfaceFeatures Features { get; }

    // two passes, back faces then front, when blended with both sides showing
    protected virtual bool BlendsInTwoPasses => false;

    protected abstract void UpdateEffect(MaterialAsset asset);

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        bool specular = Workflow.Value == LitWorkflow.Specular;
        var variant = new LitSurfaceVariant("PBS_Surface_Core", specular, LitSurfaceSource.BlendFor(AlphaHandling.Value),
            DepthWrite.Value, ZTest.LessOrEqual, Culling.Value, DepthOffsetSlope.Value != 0f || DepthOffsetUnits.Value != 0f, Features);
        if (_source == null || variant != _variant)
        {
            _variant = variant;
            bool twoPass = BlendsInTwoPasses && LitSurfaceSource.IsBlended(variant.Blend) && variant.Culling == Assets.Culling.None;
            _source = twoPass ? LitSurfaceSource.Build(variant, Assets.Culling.Front) : LitSurfaceSource.Build(variant);
            _nextPass = twoPass ? LitSurfaceSource.Build(variant, Assets.Culling.Back) : string.Empty;
        }
        asset.SetCustomShaderSource(_source);
        asset.SetNextPassShaderSource(_nextPass);
        asset.SetFloat("RenderQueue", RenderQueue.Value);

        asset.SetColor("AlbedoColor", BaseColor.Value);
        asset.SetTexture("AlbedoTexture", BaseTexture.Asset);
        asset.SetFloat2("TextureScale", Tiling.Value);
        asset.SetFloat2("TextureOffset", TilingOffset.Value);

        asset.SetTexture("NormalMap", NormalTexture.Asset);
        asset.SetFloat("NormalScale", NormalStrength.Value);
        asset.SetTexture("OcclusionMap", OcclusionTexture.Asset);

        if (specular)
        {
            asset.SetColor("SpecularColor", SpecularColor.Value);
            asset.SetTexture("SpecularMap", SpecularTexture.Asset);
        }
        else
        {
            asset.SetFloat("Metallic", Metallic.Value);
            asset.SetFloat("Smoothness", Smoothness.Value);
            asset.SetTexture("MetallicMap", MetallicTexture.Asset);
        }

        asset.SetColor("EmissiveColor", GlowColor.Value);
        asset.SetTexture("EmissiveMap", GlowTexture.Asset);

        asset.SetFloat("AlphaClip", AlphaCutoff.Value);
        asset.SetFloat("OffsetFactor", DepthOffsetSlope.Value);
        asset.SetFloat("OffsetUnits", DepthOffsetUnits.Value);

        UpdateEffect(asset);
    }
}
