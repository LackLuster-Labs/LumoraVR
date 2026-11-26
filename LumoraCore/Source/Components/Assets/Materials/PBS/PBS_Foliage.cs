// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

[ComponentCategory("Assets/Materials")]
public class PBS_Foliage : MaterialProvider, ICommonMaterial
{
    public readonly Sync<colorHDR> AlbedoColor;

    public readonly AssetRef<TextureAsset> AlbedoTexture;

    public readonly Sync<float2> TextureScale;

    public readonly Sync<float2> TextureOffset;

    public readonly AssetRef<TextureAsset> NormalMap;

    [Range(0f, 4f, "0.00")]
    public readonly Sync<float> NormalScale;

    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> Smoothness;

    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> Translucency;

    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> AlphaClip;

    public readonly Sync<bool> FlipBackNormals;

    public readonly Sync<int> RenderQueue;

    private string? _source;

    protected override MaterialType MaterialType => MaterialType.NamedShader;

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

    public PBS_Foliage()
    {
        AlbedoColor = new Sync<colorHDR>(this, colorHDR.White);
        AlbedoTexture = new AssetRef<TextureAsset>(this);
        TextureScale = new Sync<float2>(this, float2.One);
        TextureOffset = new Sync<float2>(this, float2.Zero);
        NormalMap = new AssetRef<TextureAsset>(this);
        NormalScale = new Sync<float>(this, 1f);
        Smoothness = new Sync<float>(this, 0.1f);
        Translucency = new Sync<float>(this, 0.5f);
        AlphaClip = new Sync<float>(this, 0.5f);
        FlipBackNormals = new Sync<bool>(this, false);
        RenderQueue = new Sync<int>(this, -1);
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        _source ??= PBSSurfaceSource.Build(new PBSSurfaceVariant("PBS_Foliage_Core", false, BlendMode.Cutout, ZWrite.Auto, ZTest.LessOrEqual,
            Assets.Culling.None, false, PBSSurfaceFeatures.None));
        asset.SetCustomShaderSource(_source);
        asset.SetFloat("RenderQueue", RenderQueue.Value);
        asset.SetColor("AlbedoColor", AlbedoColor.Value);
        asset.SetTexture("AlbedoTexture", AlbedoTexture.Asset);
        asset.SetFloat2("TextureScale", TextureScale.Value);
        asset.SetFloat2("TextureOffset", TextureOffset.Value);
        asset.SetTexture("NormalMap", NormalMap.Asset);
        asset.SetFloat("NormalScale", NormalScale.Value);
        asset.SetFloat("Smoothness", Smoothness.Value);
        asset.SetFloat("Translucency", Translucency.Value);
        asset.SetFloat("AlphaClip", AlphaClip.Value);
        asset.SetBool("FlipBackNormals", FlipBackNormals.Value);
    }
}
