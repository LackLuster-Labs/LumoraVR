// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

[ComponentCategory("Assets/Materials/PBS")]
public class LitFoliageMaterial : MaterialProvider, ICommonMaterial
{
    [OldName("AlbedoColor")]
    public readonly Sync<colorHDR> BaseColor;

    [OldName("AlbedoTexture")]
    public readonly AssetRef<TextureAsset> BaseTexture;

    [OldName("TextureScale")]
    public readonly Sync<float2> Tiling;

    [OldName("TextureOffset")]
    public readonly Sync<float2> TilingOffset;

    [OldName("NormalMap")]
    public readonly AssetRef<TextureAsset> NormalTexture;

    [Range(0f, 4f, "0.00")]
    [OldName("NormalScale")]
    public readonly Sync<float> NormalStrength;

    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> Smoothness;

    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> Translucency;

    [Range(0f, 1f, "0.00")]
    [OldName("AlphaClip")]
    public readonly Sync<float> AlphaCutoff;

    public readonly Sync<bool> FlipBackNormals;

    public readonly Sync<int> RenderQueue;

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

    public LitFoliageMaterial()
    {
        BaseColor = new Sync<colorHDR>(this, colorHDR.White);
        BaseTexture = new AssetRef<TextureAsset>(this);
        Tiling = new Sync<float2>(this, float2.One);
        TilingOffset = new Sync<float2>(this, float2.Zero);
        NormalTexture = new AssetRef<TextureAsset>(this);
        NormalStrength = new Sync<float>(this, 1f);
        Smoothness = new Sync<float>(this, 0.1f);
        Translucency = new Sync<float>(this, 0.5f);
        AlphaCutoff = new Sync<float>(this, 0.5f);
        FlipBackNormals = new Sync<bool>(this, false);
        RenderQueue = new Sync<int>(this, -1);
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        _source ??= LitSurfaceSource.Build(new LitSurfaceVariant("PBS_Foliage_Core", false, BlendMode.Cutout, ZWrite.Auto, ZTest.LessOrEqual,
            Assets.Culling.None, false, LitSurfaceFeatures.None));
        asset.SetCustomShaderSource(_source);
        asset.SetFloat("RenderQueue", RenderQueue.Value);
        asset.SetColor("AlbedoColor", BaseColor.Value);
        asset.SetTexture("AlbedoTexture", BaseTexture.Asset);
        asset.SetFloat2("TextureScale", Tiling.Value);
        asset.SetFloat2("TextureOffset", TilingOffset.Value);
        asset.SetTexture("NormalMap", NormalTexture.Asset);
        asset.SetFloat("NormalScale", NormalStrength.Value);
        asset.SetFloat("Smoothness", Smoothness.Value);
        asset.SetFloat("Translucency", Translucency.Value);
        asset.SetFloat("AlphaClip", AlphaCutoff.Value);
        asset.SetBool("FlipBackNormals", FlipBackNormals.Value);
    }
}
