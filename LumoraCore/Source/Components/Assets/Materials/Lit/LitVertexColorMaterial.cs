// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

// UseVertexAlpha swaps shaders cos a godot shader writing ALPHA anywhere is transparent for the whole fucking
// material -xlinka
[ComponentCategory("Assets/Materials/PBS")]
public class LitVertexColorMaterial : MaterialProvider, ICommonMaterial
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

    [Group("Base")]
    public readonly Sync<bool> UseVertexAlpha;

    [Group("Surface")]
    [OldName("NormalMap")]
    public readonly AssetRef<TextureAsset> NormalTexture;

    [Group("Surface")]
    [Range(0f, 4f, "0.00")]
    [OldName("NormalScale")]
    public readonly Sync<float> NormalStrength;

    // green read as roughness, blue as metallic, glTF packing
    [Group("Surface")]
    [OldName("MetallicMap")]
    public readonly AssetRef<TextureAsset> MetallicTexture;

    [Group("Surface")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> Metallic;

    [Group("Surface")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> Smoothness;

    [Group("Glow")]
    [OldName("EmissiveColor")]
    public readonly Sync<colorHDR> GlowColor;

    [Group("Rendering")]
    public readonly Sync<int> RenderQueue;

    protected override MaterialType MaterialType => MaterialType.LitVertexColor;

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

    public LitVertexColorMaterial()
    {
        BaseColor = new Sync<colorHDR>(this, colorHDR.White);
        BaseTexture = new AssetRef<TextureAsset>(this);
        Tiling = new Sync<float2>(this, float2.One);
        TilingOffset = new Sync<float2>(this, float2.Zero);
        UseVertexAlpha = new Sync<bool>(this, false);
        NormalTexture = new AssetRef<TextureAsset>(this);
        NormalStrength = new Sync<float>(this, 1f);
        MetallicTexture = new AssetRef<TextureAsset>(this);
        Metallic = new Sync<float>(this, 0f);
        Smoothness = new Sync<float>(this, 0.25f);
        GlowColor = new Sync<colorHDR>(this, colorHDR.Black);
        RenderQueue = new Sync<int>(this, -1);
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        // pushed first, the hook swaps the shader on this one and uniform values survive the swap
        asset.SetBool("UseVertexAlpha", UseVertexAlpha.Value);

        asset.SetColor("AlbedoColor", BaseColor.Value);
        asset.SetTexture("AlbedoTexture", BaseTexture.Asset);
        asset.SetFloat2("TextureScale", Tiling.Value);
        asset.SetFloat2("TextureOffset", TilingOffset.Value);

        asset.SetTexture("NormalMap", NormalTexture.Asset);
        asset.SetBool("UseNormalMap", NormalTexture.Asset != null);
        asset.SetFloat("NormalScale", NormalStrength.Value);

        asset.SetTexture("MetallicMap", MetallicTexture.Asset);
        asset.SetBool("UseMetallicMap", MetallicTexture.Asset != null);
        asset.SetFloat("Metallic", Metallic.Value);
        asset.SetFloat("Smoothness", Smoothness.Value);

        asset.SetColor("EmissiveColor", GlowColor.Value);
        asset.SetInt("RenderQueue", RenderQueue.Value);
    }
}
