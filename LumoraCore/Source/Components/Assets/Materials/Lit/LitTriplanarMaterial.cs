// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

// RoughnessTexture reads green, MetallicTexture blue, glTF packing, one packed texture covers both slots - xlinka
[ComponentCategory("Assets/Materials/PBS")]
public class LitTriplanarMaterial : MaterialProvider, ICommonMaterial
{
    [Group("Projection")]
    public readonly Sync<float3> Tiling;

    [Group("Projection")]
    public readonly Sync<float3> Offset;

    // 1 is a wide mush, 8 is a hard seam
    [Group("Projection")]
    [Range(1f, 16f, "0.0")]
    public readonly Sync<float> BlendSharpness;

    // on = texture fixed in world space as the object moves through it, off = object space
    [Group("Projection")]
    public readonly Sync<bool> WorldSpace;

    [Group("Base")]
    [OldName("AlbedoColor")]
    public readonly Sync<colorHDR> BaseColor;

    [Group("Base")]
    [OldName("AlbedoTexture")]
    public readonly AssetRef<TextureAsset> BaseTexture;

    [Group("Surface")]
    [OldName("NormalMap")]
    public readonly AssetRef<TextureAsset> NormalTexture;

    [Group("Surface")]
    [Range(0f, 4f, "0.00")]
    [OldName("NormalScale")]
    public readonly Sync<float> NormalStrength;

    [Group("Surface")]
    [OldName("RoughnessMap")]
    public readonly AssetRef<TextureAsset> RoughnessTexture;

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
    [OldName("AlphaClip")]
    public readonly Sync<bool> UseAlphaCutoff;

    [Group("Rendering")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> AlphaCutoff;

    [Group("Rendering")]
    public readonly Sync<int> RenderQueue;

    protected override MaterialType MaterialType => MaterialType.LitTriplanar;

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

    public LitTriplanarMaterial()
    {
        Tiling = new Sync<float3>(this, float3.One);
        Offset = new Sync<float3>(this, float3.Zero);
        BlendSharpness = new Sync<float>(this, 4f);
        WorldSpace = new Sync<bool>(this, true);
        BaseColor = new Sync<colorHDR>(this, colorHDR.White);
        BaseTexture = new AssetRef<TextureAsset>(this);
        NormalTexture = new AssetRef<TextureAsset>(this);
        NormalStrength = new Sync<float>(this, 1f);
        RoughnessTexture = new AssetRef<TextureAsset>(this);
        MetallicTexture = new AssetRef<TextureAsset>(this);
        Metallic = new Sync<float>(this, 0f);
        Smoothness = new Sync<float>(this, 0.25f);
        GlowColor = new Sync<colorHDR>(this, colorHDR.Black);
        UseAlphaCutoff = new Sync<bool>(this, false);
        AlphaCutoff = new Sync<float>(this, 0.5f);
        RenderQueue = new Sync<int>(this, -1);
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        asset.SetFloat3("Tiling", Tiling.Value);
        asset.SetFloat3("Offset", Offset.Value);
        asset.SetFloat("BlendSharpness", BlendSharpness.Value);
        asset.SetBool("WorldSpace", WorldSpace.Value);

        asset.SetColor("AlbedoColor", BaseColor.Value);
        asset.SetTexture("AlbedoTexture", BaseTexture.Asset);

        asset.SetTexture("NormalMap", NormalTexture.Asset);
        asset.SetBool("UseNormalMap", NormalTexture.Asset != null);
        asset.SetFloat("NormalScale", NormalStrength.Value);

        asset.SetTexture("RoughnessMap", RoughnessTexture.Asset);
        asset.SetBool("UseRoughnessMap", RoughnessTexture.Asset != null);
        asset.SetTexture("MetallicMap", MetallicTexture.Asset);
        asset.SetBool("UseMetallicMap", MetallicTexture.Asset != null);
        asset.SetFloat("Metallic", Metallic.Value);
        asset.SetFloat("Smoothness", Smoothness.Value);

        asset.SetColor("EmissiveColor", GlowColor.Value);

        asset.SetBool("AlphaClip", UseAlphaCutoff.Value);
        asset.SetFloat("AlphaCutoff", AlphaCutoff.Value);
        asset.SetInt("RenderQueue", RenderQueue.Value);
    }
}
