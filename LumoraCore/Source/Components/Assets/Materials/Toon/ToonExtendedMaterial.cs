// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.
//
// The shading model this drives is ported from Xiexe's Unity Shaders (XSToon),
// MIT licensed, Copyright (c) 2019 Xiexe. See LumoraGodot/Shaders/Xiexe_Core.gdshaderinc.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Assets;

[ComponentCategory("Assets/Materials/Toon")]
public class ToonExtendedMaterial : MaterialProvider, ICommonMaterial
{
    [OldName("AlbedoColor")]
    public readonly Sync<colorHDR> BaseColor;
    [OldName("AlbedoTexture")]
    public readonly AssetRef<TextureAsset> BaseTexture;
    [OldName("MainTextureScale")]
    public readonly Sync<float2> Tiling;
    [OldName("MainTextureOffset")]
    public readonly Sync<float2> TilingOffset;
    [OldName("UseVertexColors")]
    public readonly Sync<bool> UseVertexColor;
    // albedo hue rotation in turns, 0.5 = opposite colour, before saturation and lighting
    [Quantity(typeof(AngleKind), "°", Stored = "turn")]
    public readonly Sync<float> HueShift;
    // albedo toward or away from its own luminance, before lighting
    public readonly Sync<float> Saturation;

    [OldName("NormalMap")]
    public readonly AssetRef<TextureAsset> NormalTexture;
    [OldName("NormalScale")]
    public readonly Sync<float> NormalStrength;

    // the ramp IS the light response, U = wrapped N.L, V picks a row
    public readonly AssetRef<TextureAsset> ShadowRamp;
    public readonly Sync<float> ShadowRampRow;
    // only without a ramp
    [OldName("ShadowSharpness")]
    public readonly Sync<float> ShadowHardness;

    // lit side rim, gated on N.L so it only shows where light reaches unlike a plain fresnel
    public readonly Sync<colorHDR> RimColor;
    [OldName("RimIntensity")]
    public readonly Sync<float> RimStrength;
    [OldName("RimRange")]
    public readonly Sync<float> RimWidth;
    [OldName("RimThreshold")]
    public readonly Sync<float> RimStart;
    [OldName("RimSharpness")]
    public readonly Sync<float> RimHardness;
    [OldName("RimAlbedoTint")]
    public readonly Sync<float> RimBaseTint;
    [OldName("RimAttenuationEffect")]
    public readonly Sync<float> RimShadowed;

    // shadow side rim, tints the dark side and adds no light, reads as bounce
    [OldName("ShadowRim")]
    public readonly Sync<colorHDR> ShadowRimColor;
    [OldName("ShadowRimRange")]
    public readonly Sync<float> ShadowRimWidth;
    [OldName("ShadowRimThreshold")]
    public readonly Sync<float> ShadowRimStart;
    [OldName("ShadowRimSharpness")]
    public readonly Sync<float> ShadowRimHardness;
    [OldName("ShadowRimAlbedoTint")]
    public readonly Sync<float> ShadowRimBaseTint;

    [OldName("SpecularIntensity")]
    public readonly Sync<float> SpecularStrength;
    // 0 = hard toon dot, 1 = ordinary highlight
    [OldName("SpecularArea")]
    public readonly Sync<float> SpecularSize;
    public readonly Sync<float> Metallic;
    [OldName("Glossiness")]
    public readonly Sync<float> Smoothness;
    public readonly Sync<float> Reflectivity;
    // NOT glTF packing, metallic R, smoothness A
    [OldName("MetallicGlossMap")]
    public readonly AssetRef<TextureAsset> MetallicTexture;
    public readonly Sync<bool> SlidersScaleMap;

    [OldName("Matcap")]
    public readonly AssetRef<TextureAsset> MatcapTexture;
    public readonly Sync<colorHDR> MatcapTint;
    // applied after the matcap lookup, including imported texture orientation
    [OldName("MatcapScale")]
    public readonly Sync<float2> MatcapTiling;
    [OldName("MatcapOffset")]
    public readonly Sync<float2> MatcapTilingOffset;
    public readonly Sync<MatcapBlendMode> MatcapBlend;
    public readonly Sync<bool> MatcapStabilize;
    public readonly Sync<float> MatcapStrength;
    [OldName("MatcapAlbedoTint")]
    public readonly Sync<float> MatcapBaseTint;
    public readonly AssetRef<TextureAsset> MatcapMask;
    [OldName("MatcapMaskScale")]
    public readonly Sync<float2> MatcapMaskTiling;
    [OldName("MatcapMaskOffset")]
    public readonly Sync<float2> MatcapMaskTilingOffset;
    public readonly Sync<TextureUVChannel> MatcapMaskUV;
    [OldName("EmissionMap")]
    public readonly AssetRef<TextureAsset> GlowTexture;
    [OldName("EmissionColor")]
    public readonly Sync<colorHDR> GlowColor;
    [OldName("OcclusionMap")]
    public readonly AssetRef<TextureAsset> OcclusionTexture;
    [OldName("OcclusionColor")]
    public readonly Sync<colorHDR> OcclusionTint;

    // light through thin geometry like ears, fins, membranes, free while SubsurfaceColor is black since the shader
    // branches on it
    [OldName("ThicknessMap")]
    public readonly AssetRef<TextureAsset> ThicknessTexture;
    public readonly Sync<colorHDR> SubsurfaceColor;
    public readonly Sync<float> SubsurfaceDistortion;
    public readonly Sync<float> SubsurfacePower;
    public readonly Sync<float> SubsurfaceScale;

    // inverted hull on the next pass in model space metres, 1 to 3 mm reads as a character outline and 5 is already heavy
    // NOT the flat toon materials 0.1, thats a depth scaled factor
    private const float MaxOutlineMetres = 0.005f;
    private bool _warnedOutlineWidth;

    public readonly Sync<colorHDR> OutlineColor;
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> OutlineWidth;
    public readonly AssetRef<TextureAsset> OutlineMask;

    public readonly Sync<AlphaMode> AlphaMode;
    [OldName("AlphaClip")]
    public readonly Sync<float> AlphaCutoff;
    public readonly Sync<Culling> Culling;
    public readonly Sync<int> RenderQueue;

    [OldName("Outline")]
    public readonly Sync<ToonOutlineStyle> OutlineStyle;
    // outline colour times albedo colour, and albedo texture under the hull
    [OldName("OutlineAlbedoTint")]
    public readonly Sync<bool> OutlineBaseTint;

    // on = every map tiles with the albedo, how materials from before per map transforms look, off = each map has its
    // own scale and offset
    [OldName("MapsFollowAlbedo")]
    public readonly Sync<bool> MapsFollowBase;
    [OldName("NormalMapScale")]
    public readonly Sync<float2> NormalTiling;
    [OldName("NormalMapOffset")]
    public readonly Sync<float2> NormalTilingOffset;
    [OldName("MetallicGlossMapScale")]
    public readonly Sync<float2> MetallicTiling;
    [OldName("MetallicGlossMapOffset")]
    public readonly Sync<float2> MetallicTilingOffset;
    [OldName("EmissionMapScale")]
    public readonly Sync<float2> GlowTiling;
    [OldName("EmissionMapOffset")]
    public readonly Sync<float2> GlowTilingOffset;
    [OldName("OcclusionMapScale")]
    public readonly Sync<float2> OcclusionTiling;
    [OldName("OcclusionMapOffset")]
    public readonly Sync<float2> OcclusionTilingOffset;
    [OldName("ThicknessMapScale")]
    public readonly Sync<float2> ThicknessTiling;
    [OldName("ThicknessMapOffset")]
    public readonly Sync<float2> ThicknessTilingOffset;
    [OldName("AlbedoUV")]
    public readonly Sync<TextureUVChannel> BaseUV;
    public readonly Sync<TextureUVChannel> NormalUV;
    public readonly Sync<TextureUVChannel> MetallicUV;
    public readonly Sync<TextureUVChannel> OcclusionUV;
    [OldName("EmissionUV")]
    public readonly Sync<TextureUVChannel> GlowUV;
    public readonly Sync<TextureUVChannel> ThicknessUV;

    // red picks the ramp row per pixel, 0 bottom 1 top, so one ramp can shade skin, cloth and metal differently
    // unset = ShadowRampRow everywhere
    public readonly AssetRef<TextureAsset> ShadowRampMask;
    [OldName("ShadowRampMaskScale")]
    public readonly Sync<float2> ShadowRampMaskTiling;
    [OldName("ShadowRampMaskOffset")]
    public readonly Sync<float2> ShadowRampMaskTilingOffset;

    // vertex colour interpolation, Linear by default or sRGB for gradients that step evenly
    [OldName("VertexColorInterpolationSpace")]
    public readonly Sync<ColorProfile> VertexColorSpace;

    // Auto keeps the shipped variants depth pre-pass, bias is negative toward the camera, depth only
    [OldName("ZWrite")]
    public readonly Sync<ZWrite> DepthWrite;
    [OldName("OffsetFactor")]
    public readonly Sync<float> DepthOffsetSlope;
    [OldName("OffsetUnits")]
    public readonly Sync<float> DepthOffsetUnits;

    // Always with Keep is no stencil, godot has one value for test and write so the masks fold in
    [Group("Stencil")]
    public readonly Sync<byte> StencilReference;

    [Group("Stencil")]
    public readonly Sync<byte> StencilReadMask;

    [Group("Stencil")]
    public readonly Sync<byte> StencilWriteMask;

    [Group("Stencil")]
    public readonly Sync<StencilComparison> StencilCompare;

    [Group("Stencil")]
    public readonly Sync<StencilOperation> StencilPass;

    [Group("Stencil")]
    public readonly Sync<StencilOperation> StencilDepthFail;

    // the outline hull tests and writes on its own
    [Group("Outline Stencil")]
    public readonly Sync<byte> OutlineStencilReference;

    [Group("Outline Stencil")]
    public readonly Sync<byte> OutlineStencilReadMask;

    [Group("Outline Stencil")]
    public readonly Sync<byte> OutlineStencilWriteMask;

    [Group("Outline Stencil")]
    public readonly Sync<StencilComparison> OutlineStencilCompare;

    [Group("Outline Stencil")]
    public readonly Sync<StencilOperation> OutlineStencilPass;

    [Group("Outline Stencil")]
    public readonly Sync<StencilOperation> OutlineStencilDepthFail;

    // a solid stencil writer with no queue of its own goes in the opaque band, ahead of the readers and the fake shadow
    private const int StencilWriterQueue = 2000;

    // last update used generated source not a shipped file, surface or outline pass
    private bool _generatedVariant;
    private string? _outlineSource;

    protected override MaterialType MaterialType => MaterialType.ToonExtended;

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

    public ToonExtendedMaterial()
    {
        BaseColor = new Sync<colorHDR>(this, colorHDR.White);
        BaseTexture = new AssetRef<TextureAsset>(this);
        Tiling = new Sync<float2>(this, float2.One);
        TilingOffset = new Sync<float2>(this, float2.Zero);
        UseVertexColor = new Sync<bool>(this, false);
        HueShift = new Sync<float>(this, 0f);
        Saturation = new Sync<float>(this, 0f);

        NormalTexture = new AssetRef<TextureAsset>(this);
        NormalStrength = new Sync<float>(this, 1f);

        ShadowRamp = new AssetRef<TextureAsset>(this);
        ShadowRampRow = new Sync<float>(this, 0f);
        ShadowHardness = new Sync<float>(this, 0.5f);

        RimColor = new Sync<colorHDR>(this, colorHDR.White);
        RimStrength = new Sync<float>(this, 0f);
        RimWidth = new Sync<float>(this, 0.7f);
        RimStart = new Sync<float>(this, 0.1f);
        RimHardness = new Sync<float>(this, 0.1f);
        RimBaseTint = new Sync<float>(this, 0f);
        RimShadowed = new Sync<float>(this, 0f);

        ShadowRimColor = new Sync<colorHDR>(this, colorHDR.White);
        ShadowRimWidth = new Sync<float>(this, 0f);
        ShadowRimStart = new Sync<float>(this, 0.1f);
        ShadowRimHardness = new Sync<float>(this, 0.1f);
        ShadowRimBaseTint = new Sync<float>(this, 0f);

        SpecularStrength = new Sync<float>(this, 0f);
        SpecularSize = new Sync<float>(this, 0.5f);
        Metallic = new Sync<float>(this, 0f);
        Smoothness = new Sync<float>(this, 0.5f);
        Reflectivity = new Sync<float>(this, 0f);
        MetallicTexture = new AssetRef<TextureAsset>(this);

        MatcapTexture = new AssetRef<TextureAsset>(this);
        MatcapTint = new Sync<colorHDR>(this, colorHDR.White);
        MatcapTiling = new Sync<float2>(this, float2.One);
        MatcapTilingOffset = new Sync<float2>(this, float2.Zero);
        GlowTexture = new AssetRef<TextureAsset>(this);
        GlowColor = new Sync<colorHDR>(this, colorHDR.Black);
        OcclusionTexture = new AssetRef<TextureAsset>(this);
        OcclusionTint = new Sync<colorHDR>(this, colorHDR.White);

        ThicknessTexture = new AssetRef<TextureAsset>(this);
        SubsurfaceColor = new Sync<colorHDR>(this, colorHDR.Black);
        SubsurfaceDistortion = new Sync<float>(this, 0.2f);
        SubsurfacePower = new Sync<float>(this, 1f);
        SubsurfaceScale = new Sync<float>(this, 1f);

        OutlineColor = new Sync<colorHDR>(this, colorHDR.Black);
        OutlineWidth = new Sync<float>(this, 0f);
        OutlineMask = new AssetRef<TextureAsset>(this);

        AlphaMode = new Sync<AlphaMode>(this, Assets.AlphaMode.Opaque);
        AlphaCutoff = new Sync<float>(this, 0.5f);
        Culling = new Sync<Culling>(this, Assets.Culling.Back);
        RenderQueue = new Sync<int>(this, -1);

        // everything below defaults so existing content looks the same
        OutlineStyle = new Sync<ToonOutlineStyle>(this, ToonOutlineStyle.Emissive);
        OutlineBaseTint = new Sync<bool>(this, false);

        MapsFollowBase = new Sync<bool>(this, true);
        NormalTiling = new Sync<float2>(this, float2.One);
        NormalTilingOffset = new Sync<float2>(this, float2.Zero);
        MetallicTiling = new Sync<float2>(this, float2.One);
        MetallicTilingOffset = new Sync<float2>(this, float2.Zero);
        GlowTiling = new Sync<float2>(this, float2.One);
        GlowTilingOffset = new Sync<float2>(this, float2.Zero);
        OcclusionTiling = new Sync<float2>(this, float2.One);
        OcclusionTilingOffset = new Sync<float2>(this, float2.Zero);
        ThicknessTiling = new Sync<float2>(this, float2.One);
        ThicknessTilingOffset = new Sync<float2>(this, float2.Zero);
        BaseUV = new Sync<TextureUVChannel>(this, TextureUVChannel.UV1);
        NormalUV = new Sync<TextureUVChannel>(this, TextureUVChannel.UV1);
        MetallicUV = new Sync<TextureUVChannel>(this, TextureUVChannel.UV1);
        OcclusionUV = new Sync<TextureUVChannel>(this, TextureUVChannel.UV1);
        GlowUV = new Sync<TextureUVChannel>(this, TextureUVChannel.UV1);
        ThicknessUV = new Sync<TextureUVChannel>(this, TextureUVChannel.UV1);

        ShadowRampMask = new AssetRef<TextureAsset>(this);
        ShadowRampMaskTiling = new Sync<float2>(this, float2.One);
        ShadowRampMaskTilingOffset = new Sync<float2>(this, float2.Zero);

        VertexColorSpace = new Sync<ColorProfile>(this, ColorProfile.Linear);

        DepthWrite = new Sync<ZWrite>(this, Assets.ZWrite.Auto);
        DepthOffsetSlope = new Sync<float>(this, 0f);
        DepthOffsetUnits = new Sync<float>(this, 0f);

        MatcapBlend = new Sync<MatcapBlendMode>(this, MatcapBlendMode.Additive);
        MatcapStabilize = new Sync<bool>(this, true);
        MatcapStrength = new Sync<float>(this, 1f);
        MatcapBaseTint = new Sync<float>(this, 0f);
        MatcapMask = new AssetRef<TextureAsset>(this);
        MatcapMaskTiling = new Sync<float2>(this, float2.One);
        MatcapMaskTilingOffset = new Sync<float2>(this, float2.Zero);
        MatcapMaskUV = new Sync<TextureUVChannel>(this, TextureUVChannel.UV1);
        SlidersScaleMap = new Sync<bool>(this, false);

        StencilReference = new Sync<byte>(this, 0);
        StencilReadMask = new Sync<byte>(this, byte.MaxValue);
        StencilWriteMask = new Sync<byte>(this, byte.MaxValue);
        StencilCompare = new Sync<StencilComparison>(this, StencilComparison.Always);
        StencilPass = new Sync<StencilOperation>(this, StencilOperation.Keep);
        StencilDepthFail = new Sync<StencilOperation>(this, StencilOperation.Keep);
        OutlineStencilReference = new Sync<byte>(this, 0);
        OutlineStencilReadMask = new Sync<byte>(this, byte.MaxValue);
        OutlineStencilWriteMask = new Sync<byte>(this, byte.MaxValue);
        OutlineStencilCompare = new Sync<StencilComparison>(this, StencilComparison.Always);
        OutlineStencilPass = new Sync<StencilOperation>(this, StencilOperation.Keep);
        OutlineStencilDepthFail = new Sync<StencilOperation>(this, StencilOperation.Keep);
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        // culling is a compile time render_mode, of course, so this swaps the shader variant
        // it runs FIRST cos the swap keeps the uniforms but the pushes below have to land on whichever shader ends up
        // bound - xlinka
        asset.SetCulling(Culling.Value);
        // depth write and bias are compile time too, outside what the three files cover it generates its own source over
        // the same body
        // after the culling swap so the swap cant undo it
        bool depthOffset = DepthOffsetSlope.Value != 0f || DepthOffsetUnits.Value != 0f;
        string stencil = RenderModeText.Stencil(StencilCompare.Value, StencilPass.Value, StencilDepthFail.Value,
            StencilReference.Value, StencilWriteMask.Value, StencilReadMask.Value);
        _generatedVariant = MaterialVariantSource.Apply(asset,
            SurfaceSource(Culling.Value, DepthWrite.Value, depthOffset, stencil, RenderModeText.StencilReads(StencilCompare.Value)),
            SurfaceFile(Culling.Value), _generatedVariant);

        // PascalCase here, the hook snake-cases it onto the shader uniform
        asset.SetColor("BaseColor", BaseColor.Value);
        asset.SetTexture("MainTexture", BaseTexture.Asset);
        asset.SetBool("UseMainTexture", BaseTexture.Asset != null);
        asset.SetFloat2("MainTextureScale", Tiling.Value);
        asset.SetFloat2("MainTextureOffset", TilingOffset.Value);
        asset.SetBool("UseVertexColors", UseVertexColor.Value);
        asset.SetInt("VertexColorInterpolationSpace", (int)VertexColorSpace.Value);
        asset.SetFloat("HueShift", HueShift.Value);
        asset.SetFloat("Saturation", Saturation.Value);

        asset.SetBool("MapsFollowAlbedo", MapsFollowBase.Value);
        asset.SetInt("AlbedoUvSet", (int)BaseUV.Value);
        asset.SetInt("NormalUvSet", (int)NormalUV.Value);
        asset.SetInt("MetallicUvSet", (int)MetallicUV.Value);
        asset.SetInt("OcclusionUvSet", (int)OcclusionUV.Value);
        asset.SetInt("EmissionUvSet", (int)GlowUV.Value);
        asset.SetInt("ThicknessUvSet", (int)ThicknessUV.Value);
        asset.SetFloat2("NormalMapScale", NormalTiling.Value);
        asset.SetFloat2("NormalMapOffset", NormalTilingOffset.Value);
        asset.SetFloat2("MetallicGlossMapScale", MetallicTiling.Value);
        asset.SetFloat2("MetallicGlossMapOffset", MetallicTilingOffset.Value);
        asset.SetFloat2("EmissionMapScale", GlowTiling.Value);
        asset.SetFloat2("EmissionMapOffset", GlowTilingOffset.Value);
        asset.SetFloat2("OcclusionMapScale", OcclusionTiling.Value);
        asset.SetFloat2("OcclusionMapOffset", OcclusionTilingOffset.Value);
        asset.SetFloat2("ThicknessMapScale", ThicknessTiling.Value);
        asset.SetFloat2("ThicknessMapOffset", ThicknessTilingOffset.Value);
        asset.SetFloat("OffsetFactor", DepthOffsetSlope.Value);
        asset.SetFloat("OffsetUnits", DepthOffsetUnits.Value);

        asset.SetTexture("NormalMap", NormalTexture.Asset);
        asset.SetBool("UseNormalMap", NormalTexture.Asset != null);
        asset.SetFloat("NormalScale", NormalStrength.Value);

        asset.SetTexture("ShadowRamp", ShadowRamp.Asset);
        asset.SetBool("UseShadowRamp", ShadowRamp.Asset != null);
        asset.SetFloat("RampRow", ShadowRampRow.Value);
        asset.SetTexture("ShadowRampMask", ShadowRampMask.Asset);
        asset.SetBool("UseShadowRampMask", ShadowRampMask.Asset != null);
        asset.SetFloat2("ShadowRampMaskScale", ShadowRampMaskTiling.Value);
        asset.SetFloat2("ShadowRampMaskOffset", ShadowRampMaskTilingOffset.Value);
        asset.SetFloat("ShadowSharpness", ShadowHardness.Value);

        asset.SetColor("RimColor", RimColor.Value);
        asset.SetFloat("RimIntensity", RimStrength.Value);
        asset.SetFloat("RimRange", RimWidth.Value);
        asset.SetFloat("RimThreshold", RimStart.Value);
        asset.SetFloat("RimSharpness", RimHardness.Value);
        asset.SetFloat("RimAlbedoTint", RimBaseTint.Value);
        asset.SetFloat("RimAttenuationEffect", RimShadowed.Value);

        asset.SetColor("ShadowRimColor", ShadowRimColor.Value);
        asset.SetFloat("ShadowRimRange", ShadowRimWidth.Value);
        asset.SetFloat("ShadowRimThreshold", ShadowRimStart.Value);
        asset.SetFloat("ShadowRimSharpness", ShadowRimHardness.Value);
        asset.SetFloat("ShadowRimAlbedoTint", ShadowRimBaseTint.Value);

        asset.SetFloat("SpecularIntensity", SpecularStrength.Value);
        asset.SetFloat("SpecularArea", SpecularSize.Value);
        asset.SetFloat("Metallic", Metallic.Value);
        asset.SetFloat("Glossiness", Smoothness.Value);
        asset.SetFloat("Reflectivity", Reflectivity.Value);
        asset.SetTexture("MetallicGlossMap", MetallicTexture.Asset);
        asset.SetBool("UseMetallicGlossMap", MetallicTexture.Asset != null);
        asset.SetBool("SlidersScaleMap", SlidersScaleMap.Value);

        asset.SetTexture("Matcap", MatcapTexture.Asset);
        asset.SetBool("UseMatcap", MatcapTexture.Asset != null);
        asset.SetColor("MatcapTint", MatcapTint.Value);
        asset.SetFloat2("MatcapScale", MatcapTiling.Value);
        asset.SetFloat2("MatcapOffset", MatcapTilingOffset.Value);
        asset.SetInt("MatcapBlend", (int)MatcapBlend.Value);
        asset.SetBool("MatcapStabilize", MatcapStabilize.Value);
        asset.SetFloat("MatcapStrength", MatcapStrength.Value);
        asset.SetFloat("MatcapAlbedoTint", MatcapBaseTint.Value);
        asset.SetTexture("MatcapMask", MatcapMask.Asset);
        asset.SetBool("UseMatcapMask", MatcapMask.Asset != null);
        asset.SetFloat2("MatcapMaskScale", MatcapMaskTiling.Value);
        asset.SetFloat2("MatcapMaskOffset", MatcapMaskTilingOffset.Value);
        asset.SetInt("MatcapMaskUvSet", (int)MatcapMaskUV.Value);

        asset.SetTexture("EmissionMap", GlowTexture.Asset);
        asset.SetBool("UseEmissionMap", GlowTexture.Asset != null);
        asset.SetColor("EmissionColor", GlowColor.Value);

        asset.SetTexture("OcclusionMap", OcclusionTexture.Asset);
        asset.SetBool("UseOcclusionMap", OcclusionTexture.Asset != null);
        asset.SetColor("OcclusionColor", OcclusionTint.Value);

        asset.SetTexture("ThicknessMap", ThicknessTexture.Asset);
        asset.SetBool("UseThicknessMap", ThicknessTexture.Asset != null);
        asset.SetColor("SubsurfaceColor", SubsurfaceColor.Value);
        asset.SetFloat("SubsurfaceDistortion", SubsurfaceDistortion.Value);
        asset.SetFloat("SubsurfacePower", SubsurfacePower.Value);
        asset.SetFloat("SubsurfaceScale", SubsurfaceScale.Value);

        // the hook routes outline colour, width, mask and texture to the chained hull material, not the lit surface
        var outlineColor = OutlineColor.Value;
        var outlineTexture = OutlineBaseTint.Value ? BaseTexture.Asset : null;
        if (OutlineBaseTint.Value)
        {
            var albedo = BaseColor.Value;
            outlineColor = new colorHDR(outlineColor.r * albedo.r, outlineColor.g * albedo.g, outlineColor.b * albedo.b, outlineColor.a);
        }
        asset.SetColor("OutlineColor", outlineColor);
        asset.SetTexture("OutlineTexture", outlineTexture!);
        asset.SetBool("UseOutlineTexture", outlineTexture != null);
        asset.SetFloat2("OutlineTextureScale", Tiling.Value);
        asset.SetFloat2("OutlineTextureOffset", TilingOffset.Value);
        // Lit swaps the hull to a shaded source over the same body, Emissive swaps back to unshaded, a hull stencil writes
        // its own copy of either. None keeps whichever it has and draws no hull
        if (OutlineStyle.Value != ToonOutlineStyle.None)
        {
            string hullStencil = RenderModeText.Stencil(OutlineStencilCompare.Value, OutlineStencilPass.Value,
                OutlineStencilDepthFail.Value, OutlineStencilReference.Value, OutlineStencilWriteMask.Value, OutlineStencilReadMask.Value);
            var hull = OutlineSource(OutlineStyle.Value == ToonOutlineStyle.Lit, hullStencil,
                RenderModeText.StencilReads(OutlineStencilCompare.Value));
            if (hull != null)
                asset.SetNextPassShaderSource(hull);
            else if (_outlineSource != null)
                asset.SetNextPassShaderSource(EmissiveOutlineSource);
            _outlineSource = hull;
        }
        // 0.1 HERE IS NOT 0.1 THERE. extrudes in MODEL SPACE METRES, the flat toon's is a screen-space factor
        // ceiling is a drawn outline's millimetre or two, over it logs once with the authored number -xlinka
        float authoredOutline = OutlineStyle.Value == ToonOutlineStyle.None ? 0f : OutlineWidth.Value;
        float outline = System.Math.Clamp(authoredOutline, 0f, MaxOutlineMetres);
        if (authoredOutline > MaxOutlineMetres && !_warnedOutlineWidth)
        {
            _warnedOutlineWidth = true;
            Logging.Logger.Warn(
                $"XiexeToonMaterial on '{Slot?.SlotName.Value}': outline width {authoredOutline} is model-space "
                + $"metres here, clamped to {MaxOutlineMetres}. An authored value this large usually means the "
                + "source measured it in different units.");
        }
        asset.SetFloat("OutlineWidth", outline);
        asset.SetTexture("OutlineMask", OutlineMask.Asset);
        asset.SetBool("UseOutlineMask", OutlineMask.Asset != null);

        asset.SetInt("AlphaMode", (int)AlphaMode.Value);
        asset.SetFloat("AlphaClip", AlphaCutoff.Value);
        bool writesOnly = stencil.Length > 0 && !RenderModeText.StencilReads(StencilCompare.Value) && AlphaMode.Value != Assets.AlphaMode.Blend;
        asset.SetFloat("RenderQueue", RenderQueue.Value < 0 && writesOnly ? StencilWriterQueue : RenderQueue.Value);
    }

    private const string OutlineCore = "#include \"res://Shaders/XiexeOutline_Core.gdshaderinc\"\n";
    private const string LitOutlineSource = "shader_type spatial;\nrender_mode cull_front;\n#define OUTLINE_LIT\n" + OutlineCore;
    // same state as the shipped Mat_XiexeOutline
    private const string EmissiveOutlineSource = "shader_type spatial;\nrender_mode unshaded, cull_front;\n" + OutlineCore;

    // the hook loads these three by culling, nothing else on the surface needs its own file
    private static string SurfaceFile(Culling culling) => culling switch
    {
        Assets.Culling.Front => "res://Shaders/Mat_XiexeFrontCull.gdshader",
        Assets.Culling.None => "res://Shaders/Mat_XiexeDoubleSided.gdshader",
        _ => "res://Shaders/Mat_Xiexe.gdshader"
    };

    // null when a shipped file covers it, depth pre-pass, no bias, no stencil
    // a stencil reader drops the pre-pass, it ignores the stencil and would leave depth where the test failed - xlinka
    internal static string? SurfaceSource(Culling culling, ZWrite zWrite, bool depthOffset, string stencil = "", bool reads = false)
    {
        if (zWrite == Assets.ZWrite.Auto && !depthOffset && stencil.Length == 0)
            return null;
        bool readerDepth = reads && stencil.Length > 0 && zWrite == Assets.ZWrite.Auto;
        string depth = zWrite switch
        {
            Assets.ZWrite.On => "depth_draw_always",
            Assets.ZWrite.Off => "depth_draw_never",
            _ => readerDepth ? "depth_draw_always" : "depth_prepass_alpha",
        };
        string cull = culling switch
        {
            Assets.Culling.Front => "cull_front",
            Assets.Culling.None => "cull_disabled",
            _ => "cull_back",
        };
        // TRANSPARENT_PASS tells the hook this already draws in the alpha pass, no lifted copy past queue 2500
        return "shader_type spatial;\nrender_mode blend_mix, " + depth + ", " + cull + ";\n"
            + stencil
            + (zWrite == Assets.ZWrite.Auto && !readerDepth ? string.Empty : "#define EXPLICIT_DEPTH_WRITE\n")
            + (depthOffset ? "#define DEPTH_OFFSET\n" : string.Empty)
            + (stencil.Length > 0 ? "#define TRANSPARENT_PASS\n" : string.Empty)
            + "#include \"res://Shaders/Xiexe_Core.gdshaderinc\"\n";
    }

    // null when the shipped hull covers it, a reading hull moves to the alpha pass and writes its own depth
    internal static string? OutlineSource(bool lit, string stencil, bool reads)
    {
        if (stencil.Length == 0)
            return lit ? LitOutlineSource : null;
        return "shader_type spatial;\nrender_mode " + (lit ? string.Empty : "unshaded, ") + "cull_front"
            + (reads ? ", depth_draw_always" : string.Empty) + ";\n" + stencil
            + (lit ? "#define OUTLINE_LIT\n" : string.Empty)
            + (reads ? "#define TRANSPARENT_PASS\n" : string.Empty) + OutlineCore;
    }
}
