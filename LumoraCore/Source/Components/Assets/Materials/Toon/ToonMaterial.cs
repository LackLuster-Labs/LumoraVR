// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Assets;

[ComponentCategory("Assets/Materials/Toon")]
public class ToonMaterial : MaterialProvider, ICommonMaterial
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

    [Group("Normal")]
    [OldName("NormalMap")]
    public readonly AssetRef<TextureAsset> NormalTexture;

    [Group("Normal")]
    [Range(0f, 4f, "0.00")]
    [OldName("NormalScale")]
    public readonly Sync<float> NormalStrength;

    // replaces the two-tone fallback when set, wrapped N.L drives U and the texel IS the light response
    // so an authored ramp with a hard break and warm bounce under it survives import
    [Group("Shading")]
    public readonly AssetRef<TextureAsset> ShadowRamp;

    // multiplies the lit side
    [Group("Shading")]
    public readonly Sync<colorHDR> LightTint;

    // multiplies the shadow side. cool grey is the usual anime shadow, black kills the shape
    [Group("Shading")]
    public readonly Sync<colorHDR> ShadowTint;

    // terminator position and crossfade width, both in wrapped N.L units not pixels so the edge doesn't crawl with distance
    [Group("Shading")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> ShadowBoundary;

    [Group("Shading")]
    [Range(0.001f, 0.5f, "0.000")]
    public readonly Sync<float> ShadowSoftness;

    [Group("Rim")]
    public readonly Sync<colorHDR> RimColor;

    [Group("Rim")]
    [Range(0.5f, 16f, "0.0")]
    public readonly Sync<float> RimPower;

    // fresnel below this is cut, turns a soft glow into a drawn line
    [Group("Rim")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> RimBoundary;

    [Group("Outline")]
    public readonly Sync<colorHDR> OutlineColor;

    // metres of hull extrusion at unit scale, 0 removes the outline pass
    [Group("Outline")]
    [Range(0f, 0.005f, "0.0000")]
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> OutlineWidth;

    [Group("Matcap")]
    public readonly AssetRef<TextureAsset> MatcapTexture;

    [Group("Matcap")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> MatcapStrength;

    [Group("Matcap")]
    public readonly Sync<bool> MatcapAdditive;

    [Group("Glow")]
    [OldName("EmissionColor")]
    public readonly Sync<colorHDR> GlowColor;

    [Group("Glow")]
    [OldName("EmissionMap")]
    public readonly AssetRef<TextureAsset> GlowTexture;

    [Group("Glow")]
    [Range(0f, 16f, "0.00")]
    public readonly Sync<float> EmissionStrength;

    [Group("Specular")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> Metallic;

    [Group("Specular")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> Smoothness;

    // glTF packing, metallic B, roughness G. when set it drives both outright and the scalars above are ignored
    // a 0 metallic scalar would multiply the whole map away -xlinka
    [Group("Specular")]
    [OldName("MetallicMap")]
    public readonly AssetRef<TextureAsset> MetallicTexture;

    [Group("Rendering")]
    public readonly Sync<AlphaMode> AlphaMode;

    [Group("Rendering")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> AlphaCutoff;

    [Group("Rendering")]
    public readonly Sync<Culling> Culling;

    [Group("Rendering")]
    public readonly Sync<int> RenderQueue;

    protected override MaterialType MaterialType => MaterialType.Toon;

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

    public ToonMaterial()
    {
        BaseColor = new Sync<colorHDR>(this, colorHDR.White);
        BaseTexture = new AssetRef<TextureAsset>(this);
        Tiling = new Sync<float2>(this, float2.One);
        TilingOffset = new Sync<float2>(this, float2.Zero);

        NormalTexture = new AssetRef<TextureAsset>(this);
        NormalStrength = new Sync<float>(this, 1f);

        ShadowRamp = new AssetRef<TextureAsset>(this);
        LightTint = new Sync<colorHDR>(this, colorHDR.White);
        ShadowTint = new Sync<colorHDR>(this, new colorHDR(0.42f, 0.45f, 0.58f, 1f));
        ShadowBoundary = new Sync<float>(this, 0.5f);
        ShadowSoftness = new Sync<float>(this, 0.05f);

        RimColor = new Sync<colorHDR>(this, colorHDR.Black);
        RimPower = new Sync<float>(this, 4f);
        RimBoundary = new Sync<float>(this, 0f);

        OutlineColor = new Sync<colorHDR>(this, colorHDR.Black);
        OutlineWidth = new Sync<float>(this, 0f);

        MatcapTexture = new AssetRef<TextureAsset>(this);
        MatcapStrength = new Sync<float>(this, 1f);
        MatcapAdditive = new Sync<bool>(this, true);

        GlowColor = new Sync<colorHDR>(this, colorHDR.Black);
        GlowTexture = new AssetRef<TextureAsset>(this);
        EmissionStrength = new Sync<float>(this, 1f);

        Metallic = new Sync<float>(this, 0f);
        // 0 not the lit default of 0.25, a banded highlight at low gloss is a wide flat white disc over the whole lit
        // side
        // and every imported avatar would get one, looks shit. turn it up for a tight toon highlight -xlinka
        Smoothness = new Sync<float>(this, 0f);
        MetallicTexture = new AssetRef<TextureAsset>(this);

        AlphaMode = new Sync<AlphaMode>(this, Assets.AlphaMode.Opaque);
        AlphaCutoff = new Sync<float>(this, 0.5f);
        Culling = new Sync<Culling>(this, Assets.Culling.Back);
        RenderQueue = new Sync<int>(this, -1);
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        // culling is a compile-time render_mode so this swaps the shader variant. runs first cos the swap keeps the
        // uniforms
        // but the pushes below have to land on the shader that ends up bound
        asset.SetCulling(Culling.Value);

        asset.SetColor("AlbedoColor", BaseColor.Value);
        asset.SetTexture("AlbedoTexture", BaseTexture.Asset);
        asset.SetFloat2("TextureScale", Tiling.Value);
        asset.SetFloat2("TextureOffset", TilingOffset.Value);

        asset.SetTexture("NormalMap", NormalTexture.Asset);
        asset.SetBool("UseNormalMap", NormalTexture.Asset != null);
        asset.SetFloat("NormalScale", NormalStrength.Value);

        asset.SetTexture("ShadowRamp", ShadowRamp.Asset);
        asset.SetBool("UseShadowRamp", ShadowRamp.Asset != null);
        asset.SetColor("LightTint", LightTint.Value);
        asset.SetColor("ShadowTint", ShadowTint.Value);
        asset.SetFloat("ShadowBoundary", ShadowBoundary.Value);
        asset.SetFloat("ShadowSoftness", System.Math.Max(ShadowSoftness.Value, 0.001f));

        asset.SetColor("RimColor", RimColor.Value);
        asset.SetFloat("RimPower", RimPower.Value);
        asset.SetFloat("RimBoundary", RimBoundary.Value);

        asset.SetColor("OutlineColor", OutlineColor.Value);
        // Mat_ToonOutline extrudes the hull in MODEL SPACE METRES, 0.1 is a 10cm shell not a thick line
        // millimetres is the useful range, same bloody unit trap as ToonExtendedMaterial -xlinka
        asset.SetFloat("OutlineWidth", System.Math.Clamp(OutlineWidth.Value, 0f, 0.005f));

        asset.SetTexture("MatcapTexture", MatcapTexture.Asset);
        asset.SetBool("UseMatcapTexture", MatcapTexture.Asset != null);
        asset.SetFloat("MatcapStrength", MatcapStrength.Value);
        asset.SetBool("MatcapAdditive", MatcapAdditive.Value);

        asset.SetColor("EmissionColor", GlowColor.Value);
        asset.SetTexture("EmissionMap", GlowTexture.Asset);
        asset.SetBool("UseEmissionMap", GlowTexture.Asset != null);
        asset.SetFloat("EmissionStrength", EmissionStrength.Value);

        asset.SetFloat("Metallic", Metallic.Value);
        asset.SetFloat("Smoothness", Smoothness.Value);
        asset.SetTexture("MetallicMap", MetallicTexture.Asset);
        asset.SetBool("UseMetallicMap", MetallicTexture.Asset != null);

        asset.SetInt("AlphaMode", (int)AlphaMode.Value);
        asset.SetFloat("AlphaCutoff", AlphaCutoff.Value);
        asset.SetInt("RenderQueue", RenderQueue.Value);
    }
}
