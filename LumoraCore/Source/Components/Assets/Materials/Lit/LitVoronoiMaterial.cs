// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

[ComponentCategory("Assets/Materials/PBS")]
public class LitVoronoiMaterial : MaterialProvider
{
    [Group("Cells")]
    [OldName("NoiseScale")]
    public readonly Sync<float2> CellScale;
    [OldName("NoiseAnimationOffset")]
    public readonly Sync<float> CellPhase;
    [OldName("CellColorTint")]
    public readonly Sync<colorHDR> CellTint;
    [OldName("ColorGradient")]
    public readonly AssetRef<TextureAsset> CellColorRamp;
    [OldName("EmissionColor")]
    public readonly Sync<colorHDR> GlowColor;
    [OldName("EmissionGradient")]
    public readonly AssetRef<TextureAsset> GlowRamp;
    [OldName("SmoothnessGradient")]
    public readonly AssetRef<TextureAsset> SmoothnessRamp;
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> CellSmoothness;
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> CellMetallic;

    [Group("Normal")]
    [OldName("NormalMap")]
    public readonly AssetRef<TextureAsset> NormalTexture;
    public readonly Sync<float> NormalStrength;
    [OldName("NormalTextureScale")]
    public readonly Sync<float2> NormalTiling;
    [OldName("NormalTextureOffset")]
    public readonly Sync<float2> NormalTilingOffset;

    [Group("Edges")]
    [Range(0f, 1f, "0.00")]
    [OldName("EdgeThickness")]
    public readonly Sync<float> EdgeWidth;
    public readonly Sync<colorHDR> EdgeColor;
    [OldName("EdgeEmission")]
    public readonly Sync<colorHDR> EdgeGlow;
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> EdgeSmoothness;
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> EdgeMetallic;
    [Range(0f, 1f, "0.00")]
    [OldName("EdgeNormalStrength")]
    public readonly Sync<float> EdgeBumpStrength;

    // cull is a compile time render mode, of course, so its one shader file per side over a shared body and shadows
    // cast with the same faces
    [Group("Rendering")]
    public readonly Sync<Culling> Culling;

    private static readonly string[] Variants =
    {
        "res://Shaders/Mat_PBS_VoronoiCrystal.gdshader",
        "res://Shaders/Mat_PBS_VoronoiCrystalFrontCull.gdshader",
        "res://Shaders/Mat_PBS_VoronoiCrystalDoubleSided.gdshader",
    };

    protected override MaterialType MaterialType => MaterialType.NamedShader;

    public LitVoronoiMaterial()
    {
        CellScale = new Sync<float2>(this, float2.One * 10f);
        CellPhase = new Sync<float>(this, 0f);
        CellTint = new Sync<colorHDR>(this, colorHDR.White);
        CellColorRamp = new AssetRef<TextureAsset>(this);
        GlowColor = new Sync<colorHDR>(this, new colorHDR(0f, 0f, 0f, 0f));
        GlowRamp = new AssetRef<TextureAsset>(this);
        SmoothnessRamp = new AssetRef<TextureAsset>(this);
        CellSmoothness = new Sync<float>(this, 0.5f);
        CellMetallic = new Sync<float>(this, 0.1f);

        NormalTexture = new AssetRef<TextureAsset>(this);
        NormalStrength = new Sync<float>(this, 1f);
        NormalTiling = new Sync<float2>(this, float2.One);
        NormalTilingOffset = new Sync<float2>(this, float2.Zero);

        EdgeWidth = new Sync<float>(this, 0.1f);
        EdgeColor = new Sync<colorHDR>(this, colorHDR.Black);
        EdgeGlow = new Sync<colorHDR>(this, new colorHDR(0f, 0f, 0f, 0f));
        EdgeSmoothness = new Sync<float>(this, 0.8f);
        EdgeMetallic = new Sync<float>(this, 0.1f);
        EdgeBumpStrength = new Sync<float>(this, 0.5f);

        Culling = new Sync<Culling>(this, Assets.Culling.Back);
    }

    private static string ShaderFor(Culling culling) => Variants[culling switch
    {
        Assets.Culling.Front => 1,
        Assets.Culling.None => 2,
        _ => 0
    }];

    public override bool TryGetPrimaryColor(out colorHDR color)
    {
        color = CellTint.Value;
        return true;
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        asset.SetCustomShader(ShaderFor(Culling.Value));
        asset.SetCulling(Culling.Value);

        asset.SetFloat2("NoiseScale", CellScale.Value);
        asset.SetFloat("NoiseAnimationOffset", CellPhase.Value);
        asset.SetColor("CellColorTint", CellTint.Value);
        asset.SetTexture("ColorGradientTexture", CellColorRamp.Asset);
        asset.SetColor("EmissionColor", GlowColor.Value);
        asset.SetTexture("EmissionGradientTexture", GlowRamp.Asset);
        asset.SetTexture("SmoothnessGradientTexture", SmoothnessRamp.Asset);
        asset.SetFloat("CellSmoothness", CellSmoothness.Value);
        asset.SetFloat("CellMetallic", CellMetallic.Value);

        asset.SetTexture("NormalMap", NormalTexture.Asset);
        asset.SetFloat("NormalStrength", NormalStrength.Value);
        asset.SetFloat2("NormalTextureScale", NormalTiling.Value);
        asset.SetFloat2("NormalTextureOffset", NormalTilingOffset.Value);

        asset.SetFloat("EdgeThickness", EdgeWidth.Value);
        asset.SetColor("EdgeColor", EdgeColor.Value);
        asset.SetColor("EdgeEmission", EdgeGlow.Value);
        asset.SetFloat("EdgeSmoothness", EdgeSmoothness.Value);
        asset.SetFloat("EdgeMetallic", EdgeMetallic.Value);
        asset.SetFloat("EdgeNormalStrength", EdgeBumpStrength.Value);
    }
}
