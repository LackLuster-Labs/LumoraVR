// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Assets;

// Front and Behind are occlusion not face orientation, the shader compares view distance to opaque pass depth
// surfaces that never wrote depth like other overlays or sky count as not occluding -xlinka
[ComponentCategory("Assets/Materials/Unlit")]
public class UnlitFresnelOverlayMaterial : MaterialProvider, ICommonMaterial
{
    // 1 is linear, higher pins the effect to the silhouette
    [Group("Fresnel")]
    [Range(0.1f, 16f, "0.00")]
    [OldName("Exponent")]
    public readonly Sync<float> FresnelExponent;

    [Group("Visible")]
    [OldName("FrontNearColor")]
    public readonly Sync<colorHDR> FacingColor;

    [Group("Visible")]
    [OldName("FrontFarColor")]
    public readonly Sync<colorHDR> EdgeColor;

    [Group("Visible")]
    [OldName("FrontTextureScale")]
    public readonly Sync<float2> Tiling;

    [Group("Visible")]
    [OldName("FrontTextureOffset")]
    public readonly Sync<float2> TilingOffset;

    [Group("Hidden")]
    [OldName("BehindNearColor")]
    public readonly Sync<colorHDR> HiddenFacingColor;

    [Group("Hidden")]
    [OldName("BehindFarColor")]
    public readonly Sync<colorHDR> HiddenEdgeColor;

    [Group("Hidden")]
    [OldName("BehindTextureScale")]
    public readonly Sync<float2> HiddenTiling;

    [Group("Hidden")]
    [OldName("BehindTextureOffset")]
    public readonly Sync<float2> HiddenTilingOffset;

    // shared by both states, front and behind UV sets pick different parts of it
    [Group("Rendering")]
    [OldName("Texture")]
    public readonly AssetRef<TextureAsset> BaseTexture;

    [Group("Rendering")]
    public readonly Sync<bool> UseVertexColor;

    // metres of slack on the occlusion test, against depth-precision flicker
    [Group("Rendering")]
    [Range(0f, 0.5f, "0.000")]
    [Quantity(typeof(DistanceKind))]
    [OldName("DepthBias")]
    public readonly Sync<float> OcclusionBias;

    [Group("Rendering")]
    public readonly Sync<int> RenderQueue;

    // bends the front set's falloff after the exponent, the behind set keeps the plain one
    [Group("Fresnel")]
    [OldName("GammaCurve")]
    public readonly Sync<float> Gamma;

    // per-colour texture and transform, overrides the shared BaseTexture
    // empty = reads BaseTexture under its set's transform
    [Group("Visible")]
    [OldName("FrontNearTexture")]
    public readonly AssetRef<TextureAsset> FacingTexture;
    [Group("Visible")]
    [OldName("FrontNearTextureScale")]
    public readonly Sync<float2> FacingTiling;
    [Group("Visible")]
    [OldName("FrontNearTextureOffset")]
    public readonly Sync<float2> FacingTilingOffset;
    [Group("Visible")]
    [OldName("FrontFarTexture")]
    public readonly AssetRef<TextureAsset> EdgeTexture;
    [Group("Visible")]
    [OldName("FrontFarTextureScale")]
    public readonly Sync<float2> EdgeTiling;
    [Group("Visible")]
    [OldName("FrontFarTextureOffset")]
    public readonly Sync<float2> EdgeTilingOffset;
    [Group("Hidden")]
    [OldName("BehindNearTexture")]
    public readonly AssetRef<TextureAsset> HiddenFacingTexture;
    [Group("Hidden")]
    [OldName("BehindNearTextureScale")]
    public readonly Sync<float2> HiddenFacingTiling;
    [Group("Hidden")]
    [OldName("BehindNearTextureOffset")]
    public readonly Sync<float2> HiddenFacingTilingOffset;
    [Group("Hidden")]
    [OldName("BehindFarTexture")]
    public readonly AssetRef<TextureAsset> HiddenEdgeTexture;
    [Group("Hidden")]
    [OldName("BehindFarTextureScale")]
    public readonly Sync<float2> HiddenEdgeTiling;
    [Group("Hidden")]
    [OldName("BehindFarTextureOffset")]
    public readonly Sync<float2> HiddenEdgeTilingOffset;

    [Group("Rendering")]
    [OldName("NormalMap")]
    public readonly AssetRef<TextureAsset> NormalTexture;
    // every texture in polar UV around the UV square centre, angle on U, radius on V
    // power bends the radius
    [Group("Rendering")]
    [OldName("PolarUVmapping")]
    public readonly Sync<bool> PolarUV;
    [Group("Rendering")]
    [OldName("PolarPower")]
    public readonly Sync<float> PolarExponent;

    // defaults = additive, both sides, no depth. Auto writes no depth in any blend
    // Opaque and Cutout paint the colour at full strength over whats behind
    [Group("Rendering")]
    public readonly Sync<BlendMode> BlendMode;
    [Group("Rendering")]
    public readonly Sync<Culling> Culling;
    [Group("Rendering")]
    [OldName("ZWrite")]
    public readonly Sync<ZWrite> DepthWrite;
    // depth bias for the front/behind test, negative pulls toward the camera so less counts as behind
    [Group("Rendering")]
    [OldName("OffsetFactor")]
    public readonly Sync<float> DepthOffsetSlope;
    [Group("Rendering")]
    [OldName("OffsetUnits")]
    public readonly Sync<float> DepthOffsetUnits;

    // last update swapped the shipped file for a generated shader
    private bool _generatedVariant;

    protected override MaterialType MaterialType => MaterialType.FresnelOverlay;

    public colorHDR Color
    {
        get => EdgeColor.Value;
        set => EdgeColor.Value = value;
    }

    public IAssetProvider<TextureAsset> MainTexture
    {
        get => BaseTexture.Target;
        set => BaseTexture.Target = value;
    }

    public UnlitFresnelOverlayMaterial()
    {
        FresnelExponent = new Sync<float>(this, 3f);
        FacingColor = new Sync<colorHDR>(this, colorHDR.Black);
        EdgeColor = new Sync<colorHDR>(this, colorHDR.White);
        Tiling = new Sync<float2>(this, float2.One);
        TilingOffset = new Sync<float2>(this, float2.Zero);
        HiddenFacingColor = new Sync<colorHDR>(this, colorHDR.Black);
        HiddenEdgeColor = new Sync<colorHDR>(this, new colorHDR(0.25f, 0.25f, 0.25f, 1f));
        HiddenTiling = new Sync<float2>(this, float2.One);
        HiddenTilingOffset = new Sync<float2>(this, float2.Zero);
        BaseTexture = new AssetRef<TextureAsset>(this);
        UseVertexColor = new Sync<bool>(this, false);
        OcclusionBias = new Sync<float>(this, 0.005f);
        // same late band as the overlay unlit default so the two stack predictably
        RenderQueue = new Sync<int>(this, 4010);

        Gamma = new Sync<float>(this, 1f);
        FacingTexture = new AssetRef<TextureAsset>(this);
        FacingTiling = new Sync<float2>(this, float2.One);
        FacingTilingOffset = new Sync<float2>(this, float2.Zero);
        EdgeTexture = new AssetRef<TextureAsset>(this);
        EdgeTiling = new Sync<float2>(this, float2.One);
        EdgeTilingOffset = new Sync<float2>(this, float2.Zero);
        HiddenFacingTexture = new AssetRef<TextureAsset>(this);
        HiddenFacingTiling = new Sync<float2>(this, float2.One);
        HiddenFacingTilingOffset = new Sync<float2>(this, float2.Zero);
        HiddenEdgeTexture = new AssetRef<TextureAsset>(this);
        HiddenEdgeTiling = new Sync<float2>(this, float2.One);
        HiddenEdgeTilingOffset = new Sync<float2>(this, float2.Zero);
        NormalTexture = new AssetRef<TextureAsset>(this);
        PolarUV = new Sync<bool>(this, false);
        PolarExponent = new Sync<float>(this, 1f);
        BlendMode = new Sync<BlendMode>(this, Assets.BlendMode.Additive);
        Culling = new Sync<Culling>(this, Assets.Culling.None);
        DepthWrite = new Sync<ZWrite>(this, Assets.ZWrite.Auto);
        DepthOffsetSlope = new Sync<float>(this, 0f);
        DepthOffsetUnits = new Sync<float>(this, 0f);
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        asset.SetBlendMode(BlendMode.Value);
        asset.SetCulling(Culling.Value);
        _generatedVariant = MaterialVariantSource.Apply(asset, VariantSource(BlendMode.Value, Culling.Value, DepthWrite.Value),
            ShippedFile, _generatedVariant);

        asset.SetFloat("Exponent", FresnelExponent.Value);
        asset.SetFloat("GammaCurve", Gamma.Value);

        asset.SetColor("FrontNearColor", FacingColor.Value);
        asset.SetColor("FrontFarColor", EdgeColor.Value);
        asset.SetFloat2("FrontTextureScale", Tiling.Value);
        asset.SetFloat2("FrontTextureOffset", TilingOffset.Value);

        asset.SetColor("BehindNearColor", HiddenFacingColor.Value);
        asset.SetColor("BehindFarColor", HiddenEdgeColor.Value);
        asset.SetFloat2("BehindTextureScale", HiddenTiling.Value);
        asset.SetFloat2("BehindTextureOffset", HiddenTilingOffset.Value);

        asset.SetTexture("Texture", BaseTexture.Asset);
        asset.SetBool("UseVertexColor", UseVertexColor.Value);
        asset.SetFloat("DepthBias", OcclusionBias.Value);
        asset.SetInt("RenderQueue", RenderQueue.Value);

        Layer(asset, "FrontNearTexture", FacingTexture, FacingTiling, FacingTilingOffset);
        Layer(asset, "FrontFarTexture", EdgeTexture, EdgeTiling, EdgeTilingOffset);
        Layer(asset, "BehindNearTexture", HiddenFacingTexture, HiddenFacingTiling, HiddenFacingTilingOffset);
        Layer(asset, "BehindFarTexture", HiddenEdgeTexture, HiddenEdgeTiling, HiddenEdgeTilingOffset);
        asset.SetTexture("NormalMap", NormalTexture.Asset);
        asset.SetBool("UseNormalMap", NormalTexture.Asset != null);
        asset.SetBool("PolarMapping", PolarUV.Value);
        asset.SetFloat("PolarPower", PolarExponent.Value);
        asset.SetFloat("OffsetFactor", DepthOffsetSlope.Value);
        asset.SetFloat("OffsetUnits", DepthOffsetUnits.Value);
    }

    private static void Layer(MaterialAsset asset, string name, AssetRef<TextureAsset> texture, Sync<float2> scale, Sync<float2> offset)
    {
        asset.SetTexture(name, texture.Asset);
        asset.SetBool("Use" + name, texture.Asset != null);
        asset.SetFloat2(name + "Scale", scale.Value);
        asset.SetFloat2(name + "Offset", offset.Value);
    }

    private const string ShippedFile = "res://Shaders/Mat_OverlayFresnel.gdshader";

    // null in the shipped state. depth test stays off in every variant
    // the front/behind split reads scene depth itself, which only works in a pass after the opaque one
    private static string? VariantSource(BlendMode blend, Culling culling, ZWrite zWrite)
    {
        bool writesDepth = zWrite == Assets.ZWrite.On;
        if (blend == Assets.BlendMode.Additive && culling == Assets.Culling.None && !writesDepth)
            return null;
        bool opaque = !RenderModeText.IsBlended(blend);
        return "shader_type spatial;\nrender_mode unshaded, " + RenderModeText.Blend(blend) + ", "
            + (writesDepth ? "depth_draw_always" : "depth_draw_never") + ", depth_test_disabled, "
            + RenderModeText.Cull(culling) + ";\n"
            + (opaque ? "#define OVERLAY_OPAQUE\n" : string.Empty)
            + "#include \"res://Shaders/OverlayFresnel_Core.gdshaderinc\"\n";
    }
}
