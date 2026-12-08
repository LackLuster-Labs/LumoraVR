// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

public abstract class LitFrontBackBase : MaterialProvider, ICommonMaterial
{
    [Group("Front")]
    [OldName("FrontAlbedoColor")]
    public readonly Sync<colorHDR> FrontBaseColor;

    [Group("Front")]
    [OldName("FrontAlbedoTexture")]
    public readonly AssetRef<TextureAsset> FrontBaseTexture;

    [Group("Front")]
    [OldName("FrontNormalMap")]
    public readonly AssetRef<TextureAsset> FrontNormalTexture;

    [Group("Front")]
    [OldName("FrontEmissiveColor")]
    public readonly Sync<colorHDR> FrontGlowColor;

    [Group("Front")]
    [OldName("FrontEmissiveMap")]
    public readonly AssetRef<TextureAsset> FrontGlowTexture;

    [Group("Back")]
    [OldName("BackAlbedoColor")]
    public readonly Sync<colorHDR> BackBaseColor;

    [Group("Back")]
    [OldName("BackAlbedoTexture")]
    public readonly AssetRef<TextureAsset> BackBaseTexture;

    [Group("Back")]
    [OldName("BackNormalMap")]
    public readonly AssetRef<TextureAsset> BackNormalTexture;

    [Group("Back")]
    [OldName("BackEmissiveColor")]
    public readonly Sync<colorHDR> BackGlowColor;

    [Group("Back")]
    [OldName("BackEmissiveMap")]
    public readonly AssetRef<TextureAsset> BackGlowTexture;

    [Group("Surface")]
    [OldName("TextureScale")]
    public readonly Sync<float2> Tiling;

    [Group("Surface")]
    [OldName("TextureOffset")]
    public readonly Sync<float2> TilingOffset;

    [Group("Surface")]
    [Range(0f, 4f, "0.00")]
    [OldName("NormalScale")]
    public readonly Sync<float> NormalStrength;

    [Group("Rendering")]
    [OldName("AlphaClip")]
    public readonly Sync<bool> UseAlphaCutoff;

    [Group("Rendering")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> AlphaCutoff;

    [Group("Rendering")]
    public readonly Sync<int> RenderQueue;

    public colorHDR Color
    {
        get => FrontBaseColor.Value;
        set => FrontBaseColor.Value = value;
    }

    public IAssetProvider<TextureAsset> MainTexture
    {
        get => FrontBaseTexture.Target;
        set => FrontBaseTexture.Target = value;
    }

    protected LitFrontBackBase()
    {
        FrontBaseColor = new Sync<colorHDR>(this, colorHDR.White);
        FrontBaseTexture = new AssetRef<TextureAsset>(this);
        FrontNormalTexture = new AssetRef<TextureAsset>(this);
        FrontGlowColor = new Sync<colorHDR>(this, colorHDR.Black);
        FrontGlowTexture = new AssetRef<TextureAsset>(this);
        BackBaseColor = new Sync<colorHDR>(this, colorHDR.White);
        BackBaseTexture = new AssetRef<TextureAsset>(this);
        BackNormalTexture = new AssetRef<TextureAsset>(this);
        BackGlowColor = new Sync<colorHDR>(this, colorHDR.Black);
        BackGlowTexture = new AssetRef<TextureAsset>(this);
        Tiling = new Sync<float2>(this, float2.One);
        TilingOffset = new Sync<float2>(this, float2.Zero);
        NormalStrength = new Sync<float>(this, 1f);
        UseAlphaCutoff = new Sync<bool>(this, false);
        AlphaCutoff = new Sync<float>(this, 0.5f);
        RenderQueue = new Sync<int>(this, -1);
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        asset.SetColor("FrontAlbedoColor", FrontBaseColor.Value);
        asset.SetTexture("FrontAlbedoTexture", FrontBaseTexture.Asset);
        asset.SetBool("UseFrontAlbedoTexture", FrontBaseTexture.Asset != null);
        asset.SetTexture("FrontNormalMap", FrontNormalTexture.Asset);
        asset.SetBool("UseFrontNormalMap", FrontNormalTexture.Asset != null);
        asset.SetColor("FrontEmissiveColor", FrontGlowColor.Value);
        asset.SetTexture("FrontEmissiveMap", FrontGlowTexture.Asset);
        asset.SetBool("UseFrontEmissiveMap", FrontGlowTexture.Asset != null);

        asset.SetColor("BackAlbedoColor", BackBaseColor.Value);
        asset.SetTexture("BackAlbedoTexture", BackBaseTexture.Asset);
        asset.SetBool("UseBackAlbedoTexture", BackBaseTexture.Asset != null);
        asset.SetTexture("BackNormalMap", BackNormalTexture.Asset);
        asset.SetBool("UseBackNormalMap", BackNormalTexture.Asset != null);
        asset.SetColor("BackEmissiveColor", BackGlowColor.Value);
        asset.SetTexture("BackEmissiveMap", BackGlowTexture.Asset);
        asset.SetBool("UseBackEmissiveMap", BackGlowTexture.Asset != null);

        asset.SetFloat2("TextureScale", Tiling.Value);
        asset.SetFloat2("TextureOffset", TilingOffset.Value);
        asset.SetFloat("NormalScale", NormalStrength.Value);

        asset.SetBool("AlphaClip", UseAlphaCutoff.Value);
        asset.SetFloat("AlphaCutoff", AlphaCutoff.Value);
        asset.SetInt("RenderQueue", RenderQueue.Value);

        UpdateWorkflow(asset);
    }

    protected abstract void UpdateWorkflow(MaterialAsset asset);
}
