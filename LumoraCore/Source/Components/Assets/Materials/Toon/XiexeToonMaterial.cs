// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.
//
// The shading model this drives is ported from Xiexe's Unity Shaders (XSToon),
// MIT licensed, Copyright (c) 2019 Xiexe. See LumoraGodot/Shaders/Xiexe_Core.gdshaderinc.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Assets;

[ComponentCategory("Assets/Materials")]
public class XiexeToonMaterial : MaterialProvider, ICommonMaterial
{
    // ALBEDO
    public readonly Sync<colorHDR> AlbedoColor;
    public readonly AssetRef<TextureAsset> AlbedoTexture;
    public readonly Sync<float2> MainTextureScale;
    public readonly Sync<float2> MainTextureOffset;
    public readonly Sync<bool> UseVertexColors;
    // albedo hue rotation in turns, 0.5 = opposite colour, before saturation and lighting
    [Quantity(typeof(AngleKind), "°", Stored = "turn")]
    public readonly Sync<float> HueShift;
    // albedo toward or away from its own luminance, before lighting
    public readonly Sync<float> Saturation;

    // NORMAL
    public readonly AssetRef<TextureAsset> NormalMap;
    public readonly Sync<float> NormalScale;

    // SHADING RAMP
    // the ramp IS the light response, U = wrapped N.L, V picks a row
    public readonly AssetRef<TextureAsset> ShadowRamp;
    public readonly Sync<float> ShadowRampRow;
    // only without a ramp
    public readonly Sync<float> ShadowSharpness;

    // RIM lit side, gated on N.L so it only shows where light reaches unlike a plain fresnel
    public readonly Sync<colorHDR> RimColor;
    public readonly Sync<float> RimIntensity;
    public readonly Sync<float> RimRange;
    public readonly Sync<float> RimThreshold;
    public readonly Sync<float> RimSharpness;
    public readonly Sync<float> RimAlbedoTint;
    public readonly Sync<float> RimAttenuationEffect;

    // RIM shadow side, tints the dark side, adds no light, reads as bounce
    public readonly Sync<colorHDR> ShadowRim;
    public readonly Sync<float> ShadowRimRange;
    public readonly Sync<float> ShadowRimThreshold;
    public readonly Sync<float> ShadowRimSharpness;
    public readonly Sync<float> ShadowRimAlbedoTint;

    // SPECULAR
    public readonly Sync<float> SpecularIntensity;
    // 0 = hard toon dot, 1 = ordinary highlight
    public readonly Sync<float> SpecularArea;
    public readonly Sync<float> Metallic;
    public readonly Sync<float> Glossiness;
    public readonly Sync<float> Reflectivity;
    // NOT glTF packing, metallic R, smoothness A
    public readonly AssetRef<TextureAsset> MetallicGlossMap;

    // MATCAP / EMISSION / OCCLUSION
    public readonly AssetRef<TextureAsset> Matcap;
    public readonly Sync<colorHDR> MatcapTint;
    // applied to the view-space normal matcap lookup, 0..1 on both axes
    public readonly Sync<float2> MatcapScale;
    public readonly Sync<float2> MatcapOffset;
    public readonly AssetRef<TextureAsset> EmissionMap;
    public readonly Sync<colorHDR> EmissionColor;
    public readonly AssetRef<TextureAsset> OcclusionMap;
    public readonly Sync<colorHDR> OcclusionColor;

    // SUBSURFACE
    // light through thin geometry like ears, fins, membranes. free while SubsurfaceColor is black, the shader
    // branches on it
    public readonly AssetRef<TextureAsset> ThicknessMap;
    public readonly Sync<colorHDR> SubsurfaceColor;
    public readonly Sync<float> SubsurfaceDistortion;
    public readonly Sync<float> SubsurfacePower;
    public readonly Sync<float> SubsurfaceScale;

    // OUTLINE
    // inverted hull on the next pass, model-space metres. 1 to 3 mm reads as a character outline, 5 is already heavy
    // NOT the flat toon materials 0.1, thats a depth-scaled factor
    private const float MaxOutlineMetres = 0.005f;
    private bool _warnedOutlineWidth;

    public readonly Sync<colorHDR> OutlineColor;
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> OutlineWidth;
    public readonly AssetRef<TextureAsset> OutlineMask;

    // SURFACE
    public readonly Sync<AlphaMode> AlphaMode;
    public readonly Sync<float> AlphaClip;
    public readonly Sync<Culling> Culling;
    public readonly Sync<int> RenderQueue;

    // OUTLINE STYLE
    public readonly Sync<ToonOutlineStyle> Outline;
    // outline colour times albedo colour, and albedo texture under the hull
    public readonly Sync<bool> OutlineAlbedoTint;

    // MAP COORDINATES
    // on = every map tiles with the albedo, how materials from before per-map transforms look, off = each map has its
    // own scale/offset
    public readonly Sync<bool> MapsFollowAlbedo;
    public readonly Sync<float2> NormalMapScale;
    public readonly Sync<float2> NormalMapOffset;
    public readonly Sync<float2> MetallicGlossMapScale;
    public readonly Sync<float2> MetallicGlossMapOffset;
    public readonly Sync<float2> EmissionMapScale;
    public readonly Sync<float2> EmissionMapOffset;
    public readonly Sync<float2> OcclusionMapScale;
    public readonly Sync<float2> OcclusionMapOffset;
    public readonly Sync<float2> ThicknessMapScale;
    public readonly Sync<float2> ThicknessMapOffset;
    public readonly Sync<TextureUVChannel> AlbedoUV;
    public readonly Sync<TextureUVChannel> NormalUV;
    public readonly Sync<TextureUVChannel> MetallicUV;
    public readonly Sync<TextureUVChannel> OcclusionUV;
    public readonly Sync<TextureUVChannel> EmissionUV;
    public readonly Sync<TextureUVChannel> ThicknessUV;

    // red picks the ramp row per pixel, 0 bottom 1 top, so one ramp can shade skin, cloth and metal differently
    // unset = ShadowRampRow everywhere
    public readonly AssetRef<TextureAsset> ShadowRampMask;
    public readonly Sync<float2> ShadowRampMaskScale;
    public readonly Sync<float2> ShadowRampMaskOffset;

    // vertex colour interpolation, Linear by default or sRGB for gradients that step evenly
    public readonly Sync<ColorProfile> VertexColorInterpolationSpace;

    // Auto keeps the shipped variants depth pre-pass. bias is negative toward the camera, depth only
    public readonly Sync<ZWrite> ZWrite;
    public readonly Sync<float> OffsetFactor;
    public readonly Sync<float> OffsetUnits;

    // last update used generated source not a shipped file, surface or outline pass
    private bool _generatedVariant;
    private bool _litOutline;

    protected override MaterialType MaterialType => MaterialType.XiexeToon;

    // ICommonMaterial for generic tools like the colour picker and eyedropper, mapped onto this materials fields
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

    public XiexeToonMaterial()
    {
        AlbedoColor = new Sync<colorHDR>(this, colorHDR.White);
        AlbedoTexture = new AssetRef<TextureAsset>(this);
        MainTextureScale = new Sync<float2>(this, float2.One);
        MainTextureOffset = new Sync<float2>(this, float2.Zero);
        UseVertexColors = new Sync<bool>(this, false);
        HueShift = new Sync<float>(this, 0f);
        Saturation = new Sync<float>(this, 0f);

        NormalMap = new AssetRef<TextureAsset>(this);
        NormalScale = new Sync<float>(this, 1f);

        ShadowRamp = new AssetRef<TextureAsset>(this);
        ShadowRampRow = new Sync<float>(this, 0f);
        ShadowSharpness = new Sync<float>(this, 0.5f);

        RimColor = new Sync<colorHDR>(this, colorHDR.White);
        RimIntensity = new Sync<float>(this, 0f);
        RimRange = new Sync<float>(this, 0.7f);
        RimThreshold = new Sync<float>(this, 0.1f);
        RimSharpness = new Sync<float>(this, 0.1f);
        RimAlbedoTint = new Sync<float>(this, 0f);
        RimAttenuationEffect = new Sync<float>(this, 0f);

        ShadowRim = new Sync<colorHDR>(this, colorHDR.White);
        ShadowRimRange = new Sync<float>(this, 0f);
        ShadowRimThreshold = new Sync<float>(this, 0.1f);
        ShadowRimSharpness = new Sync<float>(this, 0.1f);
        ShadowRimAlbedoTint = new Sync<float>(this, 0f);

        SpecularIntensity = new Sync<float>(this, 0f);
        SpecularArea = new Sync<float>(this, 0.5f);
        Metallic = new Sync<float>(this, 0f);
        Glossiness = new Sync<float>(this, 0.5f);
        Reflectivity = new Sync<float>(this, 0f);
        MetallicGlossMap = new AssetRef<TextureAsset>(this);

        Matcap = new AssetRef<TextureAsset>(this);
        MatcapTint = new Sync<colorHDR>(this, colorHDR.White);
        MatcapScale = new Sync<float2>(this, float2.One);
        MatcapOffset = new Sync<float2>(this, float2.Zero);
        EmissionMap = new AssetRef<TextureAsset>(this);
        EmissionColor = new Sync<colorHDR>(this, colorHDR.Black);
        OcclusionMap = new AssetRef<TextureAsset>(this);
        OcclusionColor = new Sync<colorHDR>(this, colorHDR.White);

        ThicknessMap = new AssetRef<TextureAsset>(this);
        SubsurfaceColor = new Sync<colorHDR>(this, colorHDR.Black);
        SubsurfaceDistortion = new Sync<float>(this, 0.2f);
        SubsurfacePower = new Sync<float>(this, 1f);
        SubsurfaceScale = new Sync<float>(this, 1f);

        OutlineColor = new Sync<colorHDR>(this, colorHDR.Black);
        OutlineWidth = new Sync<float>(this, 0f);
        OutlineMask = new AssetRef<TextureAsset>(this);

        AlphaMode = new Sync<AlphaMode>(this, Assets.AlphaMode.Opaque);
        AlphaClip = new Sync<float>(this, 0.5f);
        Culling = new Sync<Culling>(this, Assets.Culling.Back);
        RenderQueue = new Sync<int>(this, -1);

        // everything below defaults so existing content looks the same
        Outline = new Sync<ToonOutlineStyle>(this, ToonOutlineStyle.Emissive);
        OutlineAlbedoTint = new Sync<bool>(this, false);

        MapsFollowAlbedo = new Sync<bool>(this, true);
        NormalMapScale = new Sync<float2>(this, float2.One);
        NormalMapOffset = new Sync<float2>(this, float2.Zero);
        MetallicGlossMapScale = new Sync<float2>(this, float2.One);
        MetallicGlossMapOffset = new Sync<float2>(this, float2.Zero);
        EmissionMapScale = new Sync<float2>(this, float2.One);
        EmissionMapOffset = new Sync<float2>(this, float2.Zero);
        OcclusionMapScale = new Sync<float2>(this, float2.One);
        OcclusionMapOffset = new Sync<float2>(this, float2.Zero);
        ThicknessMapScale = new Sync<float2>(this, float2.One);
        ThicknessMapOffset = new Sync<float2>(this, float2.Zero);
        AlbedoUV = new Sync<TextureUVChannel>(this, TextureUVChannel.UV1);
        NormalUV = new Sync<TextureUVChannel>(this, TextureUVChannel.UV1);
        MetallicUV = new Sync<TextureUVChannel>(this, TextureUVChannel.UV1);
        OcclusionUV = new Sync<TextureUVChannel>(this, TextureUVChannel.UV1);
        EmissionUV = new Sync<TextureUVChannel>(this, TextureUVChannel.UV1);
        ThicknessUV = new Sync<TextureUVChannel>(this, TextureUVChannel.UV1);

        ShadowRampMask = new AssetRef<TextureAsset>(this);
        ShadowRampMaskScale = new Sync<float2>(this, float2.One);
        ShadowRampMaskOffset = new Sync<float2>(this, float2.Zero);

        VertexColorInterpolationSpace = new Sync<ColorProfile>(this, ColorProfile.Linear);

        ZWrite = new Sync<ZWrite>(this, Assets.ZWrite.Auto);
        OffsetFactor = new Sync<float>(this, 0f);
        OffsetUnits = new Sync<float>(this, 0f);
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        // culling is a compile-time render_mode so this swaps the shader variant. runs FIRST cos the swap keeps the
        // uniforms
        // but the pushes below have to land on the shader that ends up bound
        asset.SetCulling(Culling.Value);
        // depth write and bias are compile-time too. outside what the three files cover it generates its own source
        // over the same body
        // after the culling swap so the swap can't undo it
        bool depthOffset = OffsetFactor.Value != 0f || OffsetUnits.Value != 0f;
        _generatedVariant = MaterialVariantSource.Apply(asset, SurfaceSource(Culling.Value, ZWrite.Value, depthOffset),
            SurfaceFile(Culling.Value), _generatedVariant);

        // PascalCase here, the hook snake-cases it onto the shader uniform
        asset.SetColor("BaseColor", AlbedoColor.Value);
        asset.SetTexture("MainTexture", AlbedoTexture.Asset);
        asset.SetBool("UseMainTexture", AlbedoTexture.Asset != null);
        asset.SetFloat2("MainTextureScale", MainTextureScale.Value);
        asset.SetFloat2("MainTextureOffset", MainTextureOffset.Value);
        asset.SetBool("UseVertexColors", UseVertexColors.Value);
        asset.SetInt("VertexColorInterpolationSpace", (int)VertexColorInterpolationSpace.Value);
        asset.SetFloat("HueShift", HueShift.Value);
        asset.SetFloat("Saturation", Saturation.Value);

        asset.SetBool("MapsFollowAlbedo", MapsFollowAlbedo.Value);
        asset.SetInt("AlbedoUvSet", (int)AlbedoUV.Value);
        asset.SetInt("NormalUvSet", (int)NormalUV.Value);
        asset.SetInt("MetallicUvSet", (int)MetallicUV.Value);
        asset.SetInt("OcclusionUvSet", (int)OcclusionUV.Value);
        asset.SetInt("EmissionUvSet", (int)EmissionUV.Value);
        asset.SetInt("ThicknessUvSet", (int)ThicknessUV.Value);
        asset.SetFloat2("NormalMapScale", NormalMapScale.Value);
        asset.SetFloat2("NormalMapOffset", NormalMapOffset.Value);
        asset.SetFloat2("MetallicGlossMapScale", MetallicGlossMapScale.Value);
        asset.SetFloat2("MetallicGlossMapOffset", MetallicGlossMapOffset.Value);
        asset.SetFloat2("EmissionMapScale", EmissionMapScale.Value);
        asset.SetFloat2("EmissionMapOffset", EmissionMapOffset.Value);
        asset.SetFloat2("OcclusionMapScale", OcclusionMapScale.Value);
        asset.SetFloat2("OcclusionMapOffset", OcclusionMapOffset.Value);
        asset.SetFloat2("ThicknessMapScale", ThicknessMapScale.Value);
        asset.SetFloat2("ThicknessMapOffset", ThicknessMapOffset.Value);
        asset.SetFloat("OffsetFactor", OffsetFactor.Value);
        asset.SetFloat("OffsetUnits", OffsetUnits.Value);

        asset.SetTexture("NormalMap", NormalMap.Asset);
        asset.SetBool("UseNormalMap", NormalMap.Asset != null);
        asset.SetFloat("NormalScale", NormalScale.Value);

        asset.SetTexture("ShadowRamp", ShadowRamp.Asset);
        asset.SetBool("UseShadowRamp", ShadowRamp.Asset != null);
        asset.SetFloat("RampRow", ShadowRampRow.Value);
        asset.SetTexture("ShadowRampMask", ShadowRampMask.Asset);
        asset.SetBool("UseShadowRampMask", ShadowRampMask.Asset != null);
        asset.SetFloat2("ShadowRampMaskScale", ShadowRampMaskScale.Value);
        asset.SetFloat2("ShadowRampMaskOffset", ShadowRampMaskOffset.Value);
        asset.SetFloat("ShadowSharpness", ShadowSharpness.Value);

        asset.SetColor("RimColor", RimColor.Value);
        asset.SetFloat("RimIntensity", RimIntensity.Value);
        asset.SetFloat("RimRange", RimRange.Value);
        asset.SetFloat("RimThreshold", RimThreshold.Value);
        asset.SetFloat("RimSharpness", RimSharpness.Value);
        asset.SetFloat("RimAlbedoTint", RimAlbedoTint.Value);
        asset.SetFloat("RimAttenuationEffect", RimAttenuationEffect.Value);

        asset.SetColor("ShadowRimColor", ShadowRim.Value);
        asset.SetFloat("ShadowRimRange", ShadowRimRange.Value);
        asset.SetFloat("ShadowRimThreshold", ShadowRimThreshold.Value);
        asset.SetFloat("ShadowRimSharpness", ShadowRimSharpness.Value);
        asset.SetFloat("ShadowRimAlbedoTint", ShadowRimAlbedoTint.Value);

        asset.SetFloat("SpecularIntensity", SpecularIntensity.Value);
        asset.SetFloat("SpecularArea", SpecularArea.Value);
        asset.SetFloat("Metallic", Metallic.Value);
        asset.SetFloat("Glossiness", Glossiness.Value);
        asset.SetFloat("Reflectivity", Reflectivity.Value);
        asset.SetTexture("MetallicGlossMap", MetallicGlossMap.Asset);
        asset.SetBool("UseMetallicGlossMap", MetallicGlossMap.Asset != null);

        asset.SetTexture("Matcap", Matcap.Asset);
        asset.SetBool("UseMatcap", Matcap.Asset != null);
        asset.SetColor("MatcapTint", MatcapTint.Value);
        asset.SetFloat2("MatcapScale", MatcapScale.Value);
        asset.SetFloat2("MatcapOffset", MatcapOffset.Value);

        asset.SetTexture("EmissionMap", EmissionMap.Asset);
        asset.SetBool("UseEmissionMap", EmissionMap.Asset != null);
        asset.SetColor("EmissionColor", EmissionColor.Value);

        asset.SetTexture("OcclusionMap", OcclusionMap.Asset);
        asset.SetBool("UseOcclusionMap", OcclusionMap.Asset != null);
        asset.SetColor("OcclusionColor", OcclusionColor.Value);

        asset.SetTexture("ThicknessMap", ThicknessMap.Asset);
        asset.SetBool("UseThicknessMap", ThicknessMap.Asset != null);
        asset.SetColor("SubsurfaceColor", SubsurfaceColor.Value);
        asset.SetFloat("SubsurfaceDistortion", SubsurfaceDistortion.Value);
        asset.SetFloat("SubsurfacePower", SubsurfacePower.Value);
        asset.SetFloat("SubsurfaceScale", SubsurfaceScale.Value);

        // the hook routes outline colour, width, mask and texture to the chained hull material, not the lit surface
        var outlineColor = OutlineColor.Value;
        var outlineTexture = OutlineAlbedoTint.Value ? AlbedoTexture.Asset : null;
        if (OutlineAlbedoTint.Value)
        {
            var albedo = AlbedoColor.Value;
            outlineColor = new colorHDR(outlineColor.r * albedo.r, outlineColor.g * albedo.g, outlineColor.b * albedo.b, outlineColor.a);
        }
        asset.SetColor("OutlineColor", outlineColor);
        asset.SetTexture("OutlineTexture", outlineTexture!);
        asset.SetBool("UseOutlineTexture", outlineTexture != null);
        asset.SetFloat2("OutlineTextureScale", MainTextureScale.Value);
        asset.SetFloat2("OutlineTextureOffset", MainTextureOffset.Value);
        // Lit swaps the hull to a shaded source over the same body, Emissive swaps back to unshaded
        // None keeps whichever it has and draws no hull
        if (Outline.Value == ToonOutlineStyle.Lit)
        {
            asset.SetNextPassShaderSource(LitOutlineSource);
            _litOutline = true;
        }
        else if (_litOutline && Outline.Value == ToonOutlineStyle.Emissive)
        {
            asset.SetNextPassShaderSource(EmissiveOutlineSource);
            _litOutline = false;
        }
        // 0.1 HERE IS NOT 0.1 THERE. extrudes in MODEL SPACE METRES, the flat toon's is a screen-space factor
        // ceiling is a drawn outline's millimetre or two, over it logs once with the authored number -xlinka
        float authoredOutline = Outline.Value == ToonOutlineStyle.None ? 0f : OutlineWidth.Value;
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
        asset.SetFloat("AlphaClip", AlphaClip.Value);
        asset.SetFloat("RenderQueue", RenderQueue.Value);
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

    // null when a shipped file covers it, depth pre-pass, no bias
    private static string? SurfaceSource(Culling culling, ZWrite zWrite, bool depthOffset)
    {
        if (zWrite == Assets.ZWrite.Auto && !depthOffset)
            return null;
        string depth = zWrite switch
        {
            Assets.ZWrite.On => "depth_draw_always",
            Assets.ZWrite.Off => "depth_draw_never",
            _ => "depth_prepass_alpha",
        };
        string cull = culling switch
        {
            Assets.Culling.Front => "cull_front",
            Assets.Culling.None => "cull_disabled",
            _ => "cull_back",
        };
        return "shader_type spatial;\nrender_mode blend_mix, " + depth + ", " + cull + ";\n"
            + (depthOffset ? "#define DEPTH_OFFSET\n" : string.Empty)
            + "#include \"res://Shaders/Xiexe_Core.gdshaderinc\"\n";
    }
}
