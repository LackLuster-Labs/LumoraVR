// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

// mask channels pick one of four tint and emission slots
// Specular RGB = reflectance, alpha = smoothness, a map replaces the colour
[ComponentCategory("Assets/Materials/PBS")]
public class LitTintMaskSpecularMaterial : MaterialProvider, ICommonMaterial
{
    [OldName("AlbedoColor0")]
    public readonly Sync<colorHDR> TintRed;
    [OldName("AlbedoColor1")]
    public readonly Sync<colorHDR> TintGreen;
    [OldName("AlbedoColor2")]
    public readonly Sync<colorHDR> TintBlue;
    [OldName("AlbedoColor3")]
    public readonly Sync<colorHDR> TintAlpha;

    [OldName("AlbedoTexture")]
    public readonly AssetRef<TextureAsset> BaseTexture;

    // one channel per colour, picks which of the four each pixel takes, own tiling
    [OldName("ColorMask")]
    public readonly AssetRef<TextureAsset> MaskTexture;

    [OldName("TextureScale")]
    public readonly Sync<float2> Tiling;
    [OldName("TextureOffset")]
    public readonly Sync<float2> TilingOffset;
    [OldName("ColorMaskScale")]
    public readonly Sync<float2> MaskTiling;
    [OldName("ColorMaskOffset")]
    public readonly Sync<float2> MaskTilingOffset;

    public readonly Sync<colorHDR> SpecularColor;
    [OldName("SpecularMap")]
    public readonly AssetRef<TextureAsset> SpecularTexture;

    [OldName("NormalMap")]
    public readonly AssetRef<TextureAsset> NormalTexture;
    [OldName("NormalScale")]
    public readonly Sync<float> NormalStrength;

    // red channel only
    [OldName("OcclusionMap")]
    public readonly AssetRef<TextureAsset> OcclusionTexture;

    [OldName("EmissiveColor0")]
    public readonly Sync<colorHDR> GlowRed;
    [OldName("EmissiveColor1")]
    public readonly Sync<colorHDR> GlowGreen;
    [OldName("EmissiveColor2")]
    public readonly Sync<colorHDR> GlowBlue;
    [OldName("EmissiveColor3")]
    public readonly Sync<colorHDR> GlowAlpha;

    [OldName("EmissiveMap")]
    public readonly AssetRef<TextureAsset> GlowTexture;

    [OldName("Transparent")]
    public readonly Sync<bool> Blended;
    [OldName("ForceZWrite")]
    public readonly Sync<bool> AlwaysWriteDepth;

    [OldName("OffsetFactor")]
    public readonly Sync<float> DepthOffsetSlope;
    [OldName("OffsetUnits")]
    public readonly Sync<float> DepthOffsetUnits;

    public readonly Sync<int> RenderQueue;

    protected override MaterialType MaterialType => MaterialType.NamedShader;

    public colorHDR Color
    {
        get => TintRed.Value;
        set => TintRed.Value = value;
    }

    public IAssetProvider<TextureAsset> MainTexture
    {
        get => BaseTexture.Target;
        set => BaseTexture.Target = value;
    }

    public LitTintMaskSpecularMaterial()
    {
        TintRed = new Sync<colorHDR>(this, new colorHDR(1f, 0f, 0f, 1f));
        TintGreen = new Sync<colorHDR>(this, new colorHDR(0f, 1f, 0f, 1f));
        TintBlue = new Sync<colorHDR>(this, new colorHDR(0f, 0f, 1f, 1f));
        TintAlpha = new Sync<colorHDR>(this, colorHDR.White);

        BaseTexture = new AssetRef<TextureAsset>(this);
        MaskTexture = new AssetRef<TextureAsset>(this);

        Tiling = new Sync<float2>(this, float2.One);
        TilingOffset = new Sync<float2>(this, float2.Zero);
        MaskTiling = new Sync<float2>(this, float2.One);
        MaskTilingOffset = new Sync<float2>(this, float2.Zero);

        SpecularColor = new Sync<colorHDR>(this, new colorHDR(0.2f, 0.2f, 0.2f, 0.25f));
        SpecularTexture = new AssetRef<TextureAsset>(this);

        NormalTexture = new AssetRef<TextureAsset>(this);
        NormalStrength = new Sync<float>(this, 1f);

        OcclusionTexture = new AssetRef<TextureAsset>(this);

        GlowRed = new Sync<colorHDR>(this, colorHDR.Black);
        GlowGreen = new Sync<colorHDR>(this, colorHDR.Black);
        GlowBlue = new Sync<colorHDR>(this, colorHDR.Black);
        GlowAlpha = new Sync<colorHDR>(this, colorHDR.Black);
        GlowTexture = new AssetRef<TextureAsset>(this);

        Blended = new Sync<bool>(this, false);
        AlwaysWriteDepth = new Sync<bool>(this, false);

        DepthOffsetSlope = new Sync<float>(this, 0f);
        DepthOffsetUnits = new Sync<float>(this, 0f);
        RenderQueue = new Sync<int>(this, -1);
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        if (MaterialVariantSource.ColorMask(true, Blended.Value, DepthOffsetSlope.Value != 0f || DepthOffsetUnits.Value != 0f) is { } biased)
            asset.SetCustomShaderSource(biased);
        else
            asset.SetCustomShader(Blended.Value
                ? "res://Shaders/Mat_PBS_ColorMaskSpecularAlpha.gdshader"
                : "res://Shaders/Mat_PBS_ColorMaskSpecular.gdshader");
        asset.SetBlendMode(Blended.Value ? BlendMode.Transparent : BlendMode.Opaque);

        asset.SetColor("AlbedoColor0", TintRed.Value);
        asset.SetColor("AlbedoColor1", TintGreen.Value);
        asset.SetColor("AlbedoColor2", TintBlue.Value);
        asset.SetColor("AlbedoColor3", TintAlpha.Value);
        asset.SetTexture("AlbedoTexture", BaseTexture.Asset);
        asset.SetTexture("ColorMask", MaskTexture.Asset);

        asset.SetFloat2("TextureScale", Tiling.Value);
        asset.SetFloat2("TextureOffset", TilingOffset.Value);
        asset.SetFloat2("ColorMaskScale", MaskTiling.Value);
        asset.SetFloat2("ColorMaskOffset", MaskTilingOffset.Value);

        asset.SetColor("SpecularColor", SpecularColor.Value);
        asset.SetTexture("SpecularMap", SpecularTexture.Asset);

        asset.SetTexture("NormalMap", NormalTexture.Asset);
        asset.SetFloat("NormalScale", NormalStrength.Value);
        asset.SetTexture("OcclusionMap", OcclusionTexture.Asset);

        asset.SetColor("EmissiveColor0", GlowRed.Value);
        asset.SetColor("EmissiveColor1", GlowGreen.Value);
        asset.SetColor("EmissiveColor2", GlowBlue.Value);
        asset.SetColor("EmissiveColor3", GlowAlpha.Value);
        asset.SetTexture("EmissiveMap", GlowTexture.Asset);

        asset.SetFloat("OffsetFactor", DepthOffsetSlope.Value);
        asset.SetFloat("OffsetUnits", DepthOffsetUnits.Value);
        asset.SetFloat("RenderQueue", RenderQueue.Value);
    }
}
