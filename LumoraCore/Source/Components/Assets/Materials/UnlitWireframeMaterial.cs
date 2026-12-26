// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Assets;

// barycentrics travel in vertex COLOR, Godot 4 has no fucking geometry shader or barycentric builtin, no other free
// slot
// "Bake Wireframe Barycentrics" unwelds first, a shared vertex cant hold three corners. unbaked draws no wires -xlinka
[ComponentCategory("Assets/Materials/Unlit")]
public class UnlitWireframeMaterial : MaterialProvider, ICommonMaterial
{
    [Group("Wires")]
    [OldName("LineColor")]
    public readonly Sync<colorHDR> WireColor;

    // pixels, held constant by screen-space derivatives
    [Group("Wires")]
    [Range(0.1f, 20f, "0.0")]
    [OldName("LineWidth")]
    public readonly Sync<float> PixelWidth;

    // off = mesh has no baked barycentrics, only the fill draws
    [Group("Wires")]
    public readonly Sync<bool> UseVertexBarycentric;

    [Group("Fill")]
    public readonly Sync<colorHDR> FillColor;

    [Group("Fill")]
    public readonly AssetRef<TextureAsset> FillTexture;

    [Group("Fill")]
    [OldName("TextureScale")]
    public readonly Sync<float2> Tiling;

    [Group("Fill")]
    [OldName("TextureOffset")]
    public readonly Sync<float2> TilingOffset;

    // swaps to the no-depth-test variant, its a compile-time render mode in godot so it cant be a uniform, cheers
    [Group("Rendering")]
    public readonly Sync<bool> DrawOverDepth;

    [Group("Rendering")]
    public readonly Sync<int> RenderQueue;

    // on = PixelWidth pixels at any distance, off = WorldWidth metres in from each edge
    [Group("Wires")]
    [OldName("ScreenSpace")]
    public readonly Sync<bool> FixedPixelWidth;
    [Group("Wires")]
    [Quantity(typeof(DistanceKind))]
    [OldName("Thickness")]
    public readonly Sync<float> WorldWidth;

    // line and fill shift to the far colours toward the silhouette, the exponent keeps the shift near the edge
    [Group("Edge Shift")]
    [OldName("UseFresnel")]
    public readonly Sync<bool> ShiftAtEdges;
    [Group("Edge Shift")]
    [OldName("FresnelExponent")]
    public readonly Sync<float> EdgeShiftExponent;
    [Group("Edge Shift")]
    [OldName("LineFarColor")]
    public readonly Sync<colorHDR> WireEdgeColor;
    [Group("Edge Shift")]
    [OldName("FillFarColor")]
    public readonly Sync<colorHDR> FillEdgeColor;

    [Group("Back Faces")]
    [OldName("UseInnerColors")]
    public readonly Sync<bool> UseBackColors;
    [Group("Back Faces")]
    [OldName("InnerLineColor")]
    public readonly Sync<colorHDR> BackWireColor;
    [Group("Back Faces")]
    [OldName("InnerFillColor")]
    public readonly Sync<colorHDR> BackFillColor;
    [Group("Back Faces")]
    [OldName("InnerLineFarColor")]
    public readonly Sync<colorHDR> BackWireEdgeColor;
    [Group("Back Faces")]
    [OldName("InnerFillFarColor")]
    public readonly Sync<colorHDR> BackFillEdgeColor;

    [Group("Fill")]
    public readonly Sync<bool> TextureTintsLines;

    // default = both faces, no depth. Auto writes depth at fill alpha 0.75 or more in any colour
    [Group("Rendering")]
    public readonly Sync<Culling> Culling;
    [Group("Rendering")]
    [OldName("ZWrite")]
    public readonly Sync<ZWrite> DepthWrite;
    // depth bias, negative toward the camera, depth only
    [Group("Rendering")]
    [OldName("OffsetFactor")]
    public readonly Sync<float> DepthOffsetSlope;
    [Group("Rendering")]
    [OldName("OffsetUnits")]
    public readonly Sync<float> DepthOffsetUnits;

    // last update used a generated shader, not a shipped file
    private bool _generatedVariant;

    protected override MaterialType MaterialType => MaterialType.Wireframe;

    public colorHDR Color
    {
        get => WireColor.Value;
        set => WireColor.Value = value;
    }

    public IAssetProvider<TextureAsset> MainTexture
    {
        get => FillTexture.Target;
        set => FillTexture.Target = value;
    }

    public UnlitWireframeMaterial()
    {
        WireColor = new Sync<colorHDR>(this, colorHDR.White);
        PixelWidth = new Sync<float>(this, 1.5f);
        UseVertexBarycentric = new Sync<bool>(this, true);
        // fill fully transparent by default, solid faces are the exception
        FillColor = new Sync<colorHDR>(this, new colorHDR(0f, 0f, 0f, 0f));
        FillTexture = new AssetRef<TextureAsset>(this);
        Tiling = new Sync<float2>(this, float2.One);
        TilingOffset = new Sync<float2>(this, float2.Zero);
        DrawOverDepth = new Sync<bool>(this, false);
        RenderQueue = new Sync<int>(this, -1);

        FixedPixelWidth = new Sync<bool>(this, true);
        WorldWidth = new Sync<float>(this, 0.001f);
        ShiftAtEdges = new Sync<bool>(this, false);
        EdgeShiftExponent = new Sync<float>(this, 1f);
        WireEdgeColor = new Sync<colorHDR>(this, colorHDR.White);
        FillEdgeColor = new Sync<colorHDR>(this, new colorHDR(1f, 1f, 1f, 0f));
        UseBackColors = new Sync<bool>(this, false);
        BackWireColor = new Sync<colorHDR>(this, new colorHDR(0f, 0f, 0f, 0.73f));
        BackFillColor = new Sync<colorHDR>(this, new colorHDR(0f, 0f, 0f, 0f));
        BackWireEdgeColor = new Sync<colorHDR>(this, new colorHDR(1f, 1f, 1f, 0.73f));
        BackFillEdgeColor = new Sync<colorHDR>(this, new colorHDR(1f, 1f, 1f, 0f));
        TextureTintsLines = new Sync<bool>(this, false);
        Culling = new Sync<Culling>(this, Assets.Culling.None);
        DepthWrite = new Sync<ZWrite>(this, Assets.ZWrite.Off);
        DepthOffsetSlope = new Sync<float>(this, 0f);
        DepthOffsetUnits = new Sync<float>(this, 0f);
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        // DrawOverDepth picks between the two shipped files so it only applies while one of them is used, a generated
        // variant sets its own depth test
        bool depthOffset = DepthOffsetSlope.Value != 0f || DepthOffsetUnits.Value != 0f;
        string? source = VariantSource(Culling.Value, WritesDepth(), DrawOverDepth.Value, depthOffset);
        _generatedVariant = MaterialVariantSource.Apply(asset, source,
            DrawOverDepth.Value ? "res://Shaders/Mat_WireframeOverlay.gdshader" : "res://Shaders/Mat_Wireframe.gdshader",
            _generatedVariant);
        if (!_generatedVariant)
            asset.SetBool("DrawOverDepth", DrawOverDepth.Value);

        asset.SetBool("ScreenSpace", FixedPixelWidth.Value);
        asset.SetFloat("Thickness", WorldWidth.Value);
        asset.SetBool("UseFresnel", ShiftAtEdges.Value);
        asset.SetFloat("FresnelExponent", EdgeShiftExponent.Value);
        asset.SetColor("LineFarColor", WireEdgeColor.Value);
        asset.SetColor("FillFarColor", FillEdgeColor.Value);
        asset.SetBool("UseInnerColors", UseBackColors.Value);
        asset.SetColor("InnerLineColor", BackWireColor.Value);
        asset.SetColor("InnerFillColor", BackFillColor.Value);
        asset.SetColor("InnerLineFarColor", BackWireEdgeColor.Value);
        asset.SetColor("InnerFillFarColor", BackFillEdgeColor.Value);
        asset.SetBool("TextureTintsLines", TextureTintsLines.Value);
        asset.SetFloat("OffsetFactor", DepthOffsetSlope.Value);
        asset.SetFloat("OffsetUnits", DepthOffsetUnits.Value);

        asset.SetColor("LineColor", WireColor.Value);
        asset.SetFloat("LineWidth", PixelWidth.Value);
        asset.SetBool("UseVertexBarycentric", UseVertexBarycentric.Value);

        asset.SetColor("FillColor", FillColor.Value);
        asset.SetTexture("FillTexture", FillTexture.Asset);
        asset.SetBool("UseFillTexture", FillTexture.Asset != null);
        asset.SetFloat2("TextureScale", Tiling.Value);
        asset.SetFloat2("TextureOffset", TilingOffset.Value);

        asset.SetInt("RenderQueue", RenderQueue.Value);
    }

    private bool WritesDepth()
    {
        if (DepthWrite.Value != Assets.ZWrite.Auto)
            return DepthWrite.Value == Assets.ZWrite.On;
        float fill = FillColor.Value.a;
        if (ShiftAtEdges.Value)
            fill = System.Math.Max(fill, FillEdgeColor.Value.a);
        if (UseBackColors.Value)
        {
            fill = System.Math.Max(fill, BackFillColor.Value.a);
            if (ShiftAtEdges.Value)
                fill = System.Math.Max(fill, BackFillEdgeColor.Value.a);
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
