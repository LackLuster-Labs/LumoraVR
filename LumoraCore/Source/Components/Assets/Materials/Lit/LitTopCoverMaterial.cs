// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

// CoverFrom is where cover starts and CoverTo full cover, measured by world normal height
// CoverTiling counts repeats across the mesh UVs
[ComponentCategory("Assets/Materials/PBS")]
public class LitTopCoverMaterial : MaterialProvider, ICommonMaterial
{
    [Group("Surface")]
    [OldName("AlbedoColor")]
    public readonly Sync<colorHDR> BaseColor;

    [Group("Surface")]
    [OldName("AlbedoTexture")]
    public readonly AssetRef<TextureAsset> BaseTexture;

    [Group("Surface")]
    [OldName("TextureScale")]
    public readonly Sync<float2> Tiling;

    [Group("Surface")]
    [OldName("TextureOffset")]
    public readonly Sync<float2> TilingOffset;

    [Group("Surface")]
    [OldName("NormalMap")]
    public readonly AssetRef<TextureAsset> NormalTexture;

    [Group("Surface")]
    [Range(0f, 4f, "0.00")]
    [OldName("NormalScale")]
    public readonly Sync<float> NormalStrength;

    [Group("Surface")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> Metallic;

    [Group("Surface")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> Smoothness;

    [Group("Cover")]
    public readonly Sync<colorHDR> CoverColor;

    [Group("Cover")]
    public readonly AssetRef<TextureAsset> CoverTexture;

    [Group("Cover")]
    [OldName("CoverNormalMap")]
    public readonly AssetRef<TextureAsset> CoverNormalTexture;

    [Group("Cover")]
    public readonly Sync<float> CoverTiling;

    [Group("Cover")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> CoverAmount;

    [Group("Cover")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> CoverFrom;

    [Group("Cover")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> CoverTo;

    [Group("Grain")]
    public readonly AssetRef<TextureAsset> GrainTexture;

    [Group("Grain")]
    public readonly Sync<float> GrainTiling;

    public readonly Sync<Culling> Culling;

    public readonly Sync<int> RenderQueue;

    private string? _source;
    private Culling _sourceCulling;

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

    public LitTopCoverMaterial()
    {
        BaseColor = new Sync<colorHDR>(this, colorHDR.White);
        BaseTexture = new AssetRef<TextureAsset>(this);
        Tiling = new Sync<float2>(this, float2.One);
        TilingOffset = new Sync<float2>(this, float2.Zero);
        NormalTexture = new AssetRef<TextureAsset>(this);
        NormalStrength = new Sync<float>(this, 1f);
        Metallic = new Sync<float>(this, 0f);
        Smoothness = new Sync<float>(this, 0.25f);
        CoverColor = new Sync<colorHDR>(this, colorHDR.White);
        CoverTexture = new AssetRef<TextureAsset>(this);
        CoverNormalTexture = new AssetRef<TextureAsset>(this);
        CoverTiling = new Sync<float>(this, 8f);
        CoverAmount = new Sync<float>(this, 1f);
        CoverFrom = new Sync<float>(this, 0.5f);
        CoverTo = new Sync<float>(this, 0.9f);
        GrainTexture = new AssetRef<TextureAsset>(this);
        GrainTiling = new Sync<float>(this, 0.2f);
        Culling = new Sync<Culling>(this, Assets.Culling.Back);
        RenderQueue = new Sync<int>(this, -1);
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        if (_source == null || _sourceCulling != Culling.Value)
        {
            _sourceCulling = Culling.Value;
            _source = LitSurfaceSource.Build(new LitSurfaceVariant("PBS_TopCover_Core", false, BlendMode.Opaque, ZWrite.Auto, ZTest.LessOrEqual,
                Culling.Value, false, LitSurfaceFeatures.None));
        }
        asset.SetCustomShaderSource(_source);
        asset.SetFloat("RenderQueue", RenderQueue.Value);
        asset.SetColor("AlbedoColor", BaseColor.Value);
        asset.SetTexture("AlbedoTexture", BaseTexture.Asset);
        asset.SetFloat2("TextureScale", Tiling.Value);
        asset.SetFloat2("TextureOffset", TilingOffset.Value);
        asset.SetTexture("NormalMap", NormalTexture.Asset);
        asset.SetFloat("NormalScale", NormalStrength.Value);
        asset.SetFloat("Metallic", Metallic.Value);
        asset.SetFloat("Smoothness", Smoothness.Value);
        asset.SetColor("CoverColor", CoverColor.Value);
        asset.SetTexture("CoverTexture", CoverTexture.Asset);
        asset.SetTexture("CoverNormalMap", CoverNormalTexture.Asset);
        asset.SetFloat("CoverTiling", CoverTiling.Value);
        asset.SetFloat("CoverAmount", CoverAmount.Value);
        asset.SetFloat("CoverFrom", CoverFrom.Value);
        asset.SetFloat("CoverTo", CoverTo.Value);
        asset.SetTexture("GrainTexture", GrainTexture.Asset);
        asset.SetFloat("GrainTiling", GrainTiling.Value);
    }
}
