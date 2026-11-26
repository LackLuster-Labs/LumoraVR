// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

[ComponentCategory("Assets/Materials")]
public class PBS_ColorMaskMetallic : MaterialProvider, ICommonMaterial
{
    // ALBEDO

    public readonly Sync<colorHDR> AlbedoColor0;
    public readonly Sync<colorHDR> AlbedoColor1;
    public readonly Sync<colorHDR> AlbedoColor2;
    public readonly Sync<colorHDR> AlbedoColor3;

    public readonly AssetRef<TextureAsset> AlbedoTexture;

    // THE MASK
    // one channel per colour, picks which of the four each pixel takes
    public readonly AssetRef<TextureAsset> ColorMask;

    public readonly Sync<float2> TextureScale;
    public readonly Sync<float2> TextureOffset;

    // mask's own transform, separate from the albedo's
    public readonly Sync<float2> ColorMaskScale;
    public readonly Sync<float2> ColorMaskOffset;

    // SURFACE

    public readonly Sync<float> Metallic;
    public readonly Sync<float> Smoothness;

    // NOT glTF's packing, red metallic, ALPHA smoothness. read it as glTF and roughness lands in the wrong fucking
    // channel -xlinka
    public readonly AssetRef<TextureAsset> MetallicMap;

    public readonly AssetRef<TextureAsset> NormalMap;
    public readonly Sync<float> NormalScale;

    public readonly AssetRef<TextureAsset> OcclusionMap;

    // EMISSION, four-way through the same mask.

    public readonly Sync<colorHDR> EmissiveColor0;
    public readonly Sync<colorHDR> EmissiveColor1;
    public readonly Sync<colorHDR> EmissiveColor2;
    public readonly Sync<colorHDR> EmissiveColor3;

    public readonly AssetRef<TextureAsset> EmissiveMap;

    // RENDERING

    public readonly Sync<bool> Transparent;

    public readonly Sync<bool> ForceZWrite;

    public readonly Sync<float> OffsetFactor;
    public readonly Sync<float> OffsetUnits;

    public readonly Sync<int> RenderQueue;

    protected override MaterialType MaterialType => MaterialType.PBS_ColorMask;

    public colorHDR Color
    {
        get => AlbedoColor0.Value;
        set => AlbedoColor0.Value = value;
    }

    public IAssetProvider<TextureAsset> MainTexture
    {
        get => AlbedoTexture.Target;
        set => AlbedoTexture.Target = value;
    }

    public PBS_ColorMaskMetallic()
    {
        // red, green, blue, white defaults so an unmasked material reads as a test pattern, not a broken white one
        AlbedoColor0 = new Sync<colorHDR>(this, new colorHDR(1f, 0f, 0f, 1f));
        AlbedoColor1 = new Sync<colorHDR>(this, new colorHDR(0f, 1f, 0f, 1f));
        AlbedoColor2 = new Sync<colorHDR>(this, new colorHDR(0f, 0f, 1f, 1f));
        AlbedoColor3 = new Sync<colorHDR>(this, colorHDR.White);

        AlbedoTexture = new AssetRef<TextureAsset>(this);
        ColorMask = new AssetRef<TextureAsset>(this);

        TextureScale = new Sync<float2>(this, float2.One);
        TextureOffset = new Sync<float2>(this, float2.Zero);
        ColorMaskScale = new Sync<float2>(this, float2.One);
        ColorMaskOffset = new Sync<float2>(this, float2.Zero);

        Metallic = new Sync<float>(this, 0f);
        Smoothness = new Sync<float>(this, 0.25f);
        MetallicMap = new AssetRef<TextureAsset>(this);

        NormalMap = new AssetRef<TextureAsset>(this);
        NormalScale = new Sync<float>(this, 1f);

        OcclusionMap = new AssetRef<TextureAsset>(this);

        EmissiveColor0 = new Sync<colorHDR>(this, colorHDR.Black);
        EmissiveColor1 = new Sync<colorHDR>(this, colorHDR.Black);
        EmissiveColor2 = new Sync<colorHDR>(this, colorHDR.Black);
        EmissiveColor3 = new Sync<colorHDR>(this, colorHDR.Black);
        EmissiveMap = new AssetRef<TextureAsset>(this);

        Transparent = new Sync<bool>(this, false);
        ForceZWrite = new Sync<bool>(this, false);

        OffsetFactor = new Sync<float>(this, 0f);
        OffsetUnits = new Sync<float>(this, 0f);
        RenderQueue = new Sync<int>(this, -1);
    }

    private bool _generatedVariant;

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        asset.SetColor("AlbedoColor0", AlbedoColor0.Value);
        asset.SetColor("AlbedoColor1", AlbedoColor1.Value);
        asset.SetColor("AlbedoColor2", AlbedoColor2.Value);
        asset.SetColor("AlbedoColor3", AlbedoColor3.Value);
        asset.SetTexture("AlbedoTexture", AlbedoTexture.Asset);
        asset.SetTexture("ColorMask", ColorMask.Asset);

        asset.SetFloat2("TextureScale", TextureScale.Value);
        asset.SetFloat2("TextureOffset", TextureOffset.Value);
        asset.SetFloat2("ColorMaskScale", ColorMaskScale.Value);
        asset.SetFloat2("ColorMaskOffset", ColorMaskOffset.Value);

        asset.SetFloat("Metallic", Metallic.Value);
        asset.SetFloat("Smoothness", Smoothness.Value);
        asset.SetTexture("MetallicMap", MetallicMap.Asset);

        asset.SetTexture("NormalMap", NormalMap.Asset);
        asset.SetFloat("NormalScale", NormalScale.Value);

        asset.SetTexture("OcclusionMap", OcclusionMap.Asset);

        asset.SetColor("EmissiveColor0", EmissiveColor0.Value);
        asset.SetColor("EmissiveColor1", EmissiveColor1.Value);
        asset.SetColor("EmissiveColor2", EmissiveColor2.Value);
        asset.SetColor("EmissiveColor3", EmissiveColor3.Value);
        asset.SetTexture("EmissiveMap", EmissiveMap.Asset);

        asset.SetBlendMode(Transparent.Value ? BlendMode.Alpha : BlendMode.Opaque);
        _generatedVariant = MaterialVariantSource.Apply(asset,
            MaterialVariantSource.ColorMask(false, Transparent.Value, OffsetFactor.Value != 0f || OffsetUnits.Value != 0f),
            Transparent.Value ? "res://Shaders/Mat_PBS_ColorMaskAlpha.gdshader" : "res://Shaders/Mat_PBS_ColorMask.gdshader",
            _generatedVariant);
        asset.SetFloat("ForceZWrite", ForceZWrite.Value ? 1f : 0f);
        asset.SetFloat("OffsetFactor", OffsetFactor.Value);
        asset.SetFloat("OffsetUnits", OffsetUnits.Value);
        asset.SetFloat("RenderQueue", RenderQueue.Value);
    }
}
