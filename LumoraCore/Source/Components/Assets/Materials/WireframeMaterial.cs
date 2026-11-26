// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Assets;

// barycentrics travel in vertex COLOR, Godot 4 has no fucking geometry shader or barycentric builtin, no other free
// slot
// "Bake Wireframe Barycentrics" unwelds first, a shared vertex cant hold three corners. unbaked draws no wires -xlinka
[ComponentCategory("Assets/Materials")]
public class WireframeMaterial : MaterialProvider, ICommonMaterial
{
    [Group("Lines")]
    public readonly Sync<colorHDR> LineColor;

    // pixels, held constant by screen-space derivatives
    [Group("Lines")]
    [Range(0.1f, 20f, "0.0")]
    public readonly Sync<float> LineWidth;

    // off = mesh has no baked barycentrics, only the fill draws
    [Group("Lines")]
    public readonly Sync<bool> UseVertexBarycentric;

    [Group("Fill")]
    public readonly Sync<colorHDR> FillColor;

    [Group("Fill")]
    public readonly AssetRef<TextureAsset> FillTexture;

    [Group("Fill")]
    public readonly Sync<float2> TextureScale;

    [Group("Fill")]
    public readonly Sync<float2> TextureOffset;

    // swaps to the no-depth-test variant, its a compile-time render mode in godot so it cant be a uniform, cheers
    [Group("Rendering")]
    public readonly Sync<bool> DrawOverDepth;

    [Group("Rendering")]
    public readonly Sync<int> RenderQueue;

    // on = LineWidth pixels at any distance, off = Thickness metres in from each edge
    [Group("Lines")]
    public readonly Sync<bool> ScreenSpace;
    [Group("Lines")]
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Thickness;

    // line and fill shift to the far colours toward the silhouette, the exponent keeps the shift near the edge
    [Group("Fresnel")]
    public readonly Sync<bool> UseFresnel;
    [Group("Fresnel")]
    public readonly Sync<float> FresnelExponent;
    [Group("Fresnel")]
    public readonly Sync<colorHDR> LineFarColor;
    [Group("Fresnel")]
    public readonly Sync<colorHDR> FillFarColor;

    [Group("Inner")]
    public readonly Sync<bool> UseInnerColors;
    [Group("Inner")]
    public readonly Sync<colorHDR> InnerLineColor;
    [Group("Inner")]
    public readonly Sync<colorHDR> InnerFillColor;
    [Group("Inner")]
    public readonly Sync<colorHDR> InnerLineFarColor;
    [Group("Inner")]
    public readonly Sync<colorHDR> InnerFillFarColor;

    // fill texture multiplies the lines too
    [Group("Fill")]
    public readonly Sync<bool> TextureTintsLines;

    // default = both faces, no depth. Auto writes depth at fill alpha 0.75 or more in any colour
    [Group("Rendering")]
    public readonly Sync<Culling> Culling;
    [Group("Rendering")]
    public readonly Sync<ZWrite> ZWrite;
    // DEPTH BIAS negative toward the camera, depth only
    [Group("Rendering")]
    public readonly Sync<float> OffsetFactor;
    [Group("Rendering")]
    public readonly Sync<float> OffsetUnits;

    // last update used a generated shader, not a shipped file
    private bool _generatedVariant;

    protected override MaterialType MaterialType => MaterialType.Wireframe;

    public colorHDR Color
    {
        get => LineColor.Value;
        set => LineColor.Value = value;
    }

    public IAssetProvider<TextureAsset> MainTexture
    {
        get => FillTexture.Target;
        set => FillTexture.Target = value;
    }

    public WireframeMaterial()
    {
        LineColor = new Sync<colorHDR>(this, colorHDR.White);
        LineWidth = new Sync<float>(this, 1.5f);
        UseVertexBarycentric = new Sync<bool>(this, true);
        // fill fully transparent by default, solid faces are the exception
        FillColor = new Sync<colorHDR>(this, new colorHDR(0f, 0f, 0f, 0f));
        FillTexture = new AssetRef<TextureAsset>(this);
        TextureScale = new Sync<float2>(this, float2.One);
        TextureOffset = new Sync<float2>(this, float2.Zero);
        DrawOverDepth = new Sync<bool>(this, false);
        RenderQueue = new Sync<int>(this, -1);

        ScreenSpace = new Sync<bool>(this, true);
        Thickness = new Sync<float>(this, 0.001f);
        UseFresnel = new Sync<bool>(this, false);
        FresnelExponent = new Sync<float>(this, 1f);
        LineFarColor = new Sync<colorHDR>(this, colorHDR.White);
        FillFarColor = new Sync<colorHDR>(this, new colorHDR(1f, 1f, 1f, 0f));
        UseInnerColors = new Sync<bool>(this, false);
        InnerLineColor = new Sync<colorHDR>(this, new colorHDR(0f, 0f, 0f, 0.73f));
        InnerFillColor = new Sync<colorHDR>(this, new colorHDR(0f, 0f, 0f, 0f));
        InnerLineFarColor = new Sync<colorHDR>(this, new colorHDR(1f, 1f, 1f, 0.73f));
        InnerFillFarColor = new Sync<colorHDR>(this, new colorHDR(1f, 1f, 1f, 0f));
        TextureTintsLines = new Sync<bool>(this, false);
        Culling = new Sync<Culling>(this, Assets.Culling.None);
        ZWrite = new Sync<ZWrite>(this, Assets.ZWrite.Off);
        OffsetFactor = new Sync<float>(this, 0f);
        OffsetUnits = new Sync<float>(this, 0f);
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        // DrawOverDepth picks between the two shipped files, so it only applies while one is used. a generated
        // variant sets its own depth test
        bool depthOffset = OffsetFactor.Value != 0f || OffsetUnits.Value != 0f;
        string? source = VariantSource(Culling.Value, WritesDepth(), DrawOverDepth.Value, depthOffset);
        _generatedVariant = MaterialVariantSource.Apply(asset, source,
            DrawOverDepth.Value ? "res://Shaders/Mat_WireframeOverlay.gdshader" : "res://Shaders/Mat_Wireframe.gdshader",
            _generatedVariant);
        if (!_generatedVariant)
            asset.SetBool("DrawOverDepth", DrawOverDepth.Value);

        asset.SetBool("ScreenSpace", ScreenSpace.Value);
        asset.SetFloat("Thickness", Thickness.Value);
        asset.SetBool("UseFresnel", UseFresnel.Value);
        asset.SetFloat("FresnelExponent", FresnelExponent.Value);
        asset.SetColor("LineFarColor", LineFarColor.Value);
        asset.SetColor("FillFarColor", FillFarColor.Value);
        asset.SetBool("UseInnerColors", UseInnerColors.Value);
        asset.SetColor("InnerLineColor", InnerLineColor.Value);
        asset.SetColor("InnerFillColor", InnerFillColor.Value);
        asset.SetColor("InnerLineFarColor", InnerLineFarColor.Value);
        asset.SetColor("InnerFillFarColor", InnerFillFarColor.Value);
        asset.SetBool("TextureTintsLines", TextureTintsLines.Value);
        asset.SetFloat("OffsetFactor", OffsetFactor.Value);
        asset.SetFloat("OffsetUnits", OffsetUnits.Value);

        asset.SetColor("LineColor", LineColor.Value);
        asset.SetFloat("LineWidth", LineWidth.Value);
        asset.SetBool("UseVertexBarycentric", UseVertexBarycentric.Value);

        asset.SetColor("FillColor", FillColor.Value);
        asset.SetTexture("FillTexture", FillTexture.Asset);
        asset.SetBool("UseFillTexture", FillTexture.Asset != null);
        asset.SetFloat2("TextureScale", TextureScale.Value);
        asset.SetFloat2("TextureOffset", TextureOffset.Value);

        asset.SetInt("RenderQueue", RenderQueue.Value);
    }

    private bool WritesDepth()
    {
        if (ZWrite.Value != Assets.ZWrite.Auto)
            return ZWrite.Value == Assets.ZWrite.On;
        float fill = FillColor.Value.a;
        if (UseFresnel.Value)
            fill = System.Math.Max(fill, FillFarColor.Value.a);
        if (UseInnerColors.Value)
        {
            fill = System.Math.Max(fill, InnerFillColor.Value.a);
            if (UseFresnel.Value)
                fill = System.Math.Max(fill, InnerFillFarColor.Value.a);
        }
        return fill >= 0.75f;
    }

    // null when a shipped file covers it, both faces, no depth write, no bias
    private static string? VariantSource(Culling culling, bool writesDepth, bool overDepth, bool depthOffset)
    {
        if (culling == Assets.Culling.None && !writesDepth && !depthOffset)
            return null;
        return "shader_type spatial;\nrender_mode unshaded, blend_mix, "
            + (writesDepth ? "depth_draw_always" : "depth_draw_never")
            + (overDepth ? ", depth_test_disabled" : string.Empty)
            + ", " + RenderModeText.Cull(culling) + ";\n"
            + (depthOffset ? "#define DEPTH_OFFSET\n" : string.Empty)
            + "#include \"res://Shaders/Wireframe_Core.gdshaderinc\"\n";
    }
}
