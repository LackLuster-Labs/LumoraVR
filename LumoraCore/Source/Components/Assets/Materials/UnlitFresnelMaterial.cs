// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

// facing and edge are about the normal not distance. head on is FacingColor, silhouette is EdgeColor -xlinka
[ComponentCategory("Assets/Materials/Unlit")]
public class UnlitFresnelMaterial : MaterialProvider
{
    [OldName("Exponent")]
    public readonly Sync<float> FresnelExponent;

    // applied to the fresnel term AFTER the exponent so the falloff bends without moving the rim
    [OldName("GammaCurve")]
    public readonly Sync<float> Gamma;

    [OldName("NearColor")]
    public readonly Sync<colorHDR> FacingColor;
    [OldName("FarColor")]
    public readonly Sync<colorHDR> EdgeColor;
    public readonly Sync<bool> UseVertexColor;

    [OldName("NearTexture")]
    public readonly AssetRef<TextureAsset> FacingTexture;
    [OldName("NearTextureScale")]
    public readonly Sync<float2> FacingTiling;
    [OldName("NearTextureOffset")]
    public readonly Sync<float2> FacingTilingOffset;

    [OldName("FarTexture")]
    public readonly AssetRef<TextureAsset> EdgeTexture;
    [OldName("FarTextureScale")]
    public readonly Sync<float2> EdgeTiling;
    [OldName("FarTextureOffset")]
    public readonly Sync<float2> EdgeTilingOffset;

    [OldName("NormalMap")]
    public readonly AssetRef<TextureAsset> NormalTexture;
    [OldName("NormalScale")]
    public readonly Sync<float> NormalStrength;

    // mask RGB folds to one factor times its alpha, then scales this material's alpha or clips against the cutoff
    public readonly AssetRef<TextureAsset> MaskTexture;
    [OldName("MaskScale")]
    public readonly Sync<float2> MaskTiling;
    [OldName("MaskOffset")]
    public readonly Sync<float2> MaskTilingOffset;
    public readonly Sync<MaskTextureMode> MaskMode;

    public readonly Sync<float> AlphaCutoff;
    public readonly Sync<BlendMode> BlendMode;
    public readonly Sync<Culling> Culling;

    // vertex colour interpolation, Linear or sRGB for gradients that step evenly to the eye
    [OldName("VertexColorInterpolationSpace")]
    public readonly Sync<ColorProfile> VertexColorSpace;

    // Auto = whatever the blend mode implies
    // DepthTest = Greater and GreaterOrEqual draw only where hidden, Always through everything, Never not at all
    // Equal and NotEqual have no counterpart here and test normally
    [OldName("ZWrite")]
    public readonly Sync<ZWrite> DepthWrite;
    [OldName("ZTest")]
    public readonly Sync<ZTest> DepthTest;

    // depth bias, negative toward the camera, positive away, depth only
    [OldName("OffsetFactor")]
    public readonly Sync<float> DepthOffsetSlope;
    [OldName("OffsetUnits")]
    public readonly Sync<float> DepthOffsetUnits;

    // -1 = default
    public readonly Sync<int> RenderQueue;

    // both colour textures in polar UV around the UV square centre, angle on U, radius on V
    // power bends the radius
    [OldName("PolarUVmapping")]
    public readonly Sync<bool> PolarUV;
    [OldName("PolarPower")]
    public readonly Sync<float> PolarExponent;

    // last update swapped the shipped file for a generated shader
    private bool _generatedVariant;

    protected override MaterialType MaterialType => MaterialType.Fresnel;

    public UnlitFresnelMaterial()
    {
        FresnelExponent = new Sync<float>(this, 1f);
        Gamma = new Sync<float>(this, 1f);

        FacingColor = new Sync<colorHDR>(this, colorHDR.White);
        EdgeColor = new Sync<colorHDR>(this, colorHDR.Black);
        UseVertexColor = new Sync<bool>(this, false);

        FacingTexture = new AssetRef<TextureAsset>(this);
        FacingTiling = new Sync<float2>(this, float2.One);
        FacingTilingOffset = new Sync<float2>(this, float2.Zero);

        EdgeTexture = new AssetRef<TextureAsset>(this);
        EdgeTiling = new Sync<float2>(this, float2.One);
        EdgeTilingOffset = new Sync<float2>(this, float2.Zero);

        NormalTexture = new AssetRef<TextureAsset>(this);
        NormalStrength = new Sync<float>(this, 1f);

        MaskTexture = new AssetRef<TextureAsset>(this);
        MaskTiling = new Sync<float2>(this, float2.One);
        MaskTilingOffset = new Sync<float2>(this, float2.Zero);
        MaskMode = new Sync<MaskTextureMode>(this, MaskTextureMode.MultiplyAlpha);

        AlphaCutoff = new Sync<float>(this, 0.5f);
        BlendMode = new Sync<BlendMode>(this, Assets.BlendMode.Opaque);
        Culling = new Sync<Culling>(this, Assets.Culling.Back);

        // everything below defaults off or neutral so existing fresnel content looks the same
        VertexColorSpace = new Sync<ColorProfile>(this, ColorProfile.Linear);
        DepthWrite = new Sync<ZWrite>(this, Assets.ZWrite.Auto);
        DepthTest = new Sync<ZTest>(this, Assets.ZTest.LessOrEqual);
        DepthOffsetSlope = new Sync<float>(this, 0f);
        DepthOffsetUnits = new Sync<float>(this, 0f);
        RenderQueue = new Sync<int>(this, -1);
        PolarUV = new Sync<bool>(this, false);
        PolarExponent = new Sync<float>(this, 1f);
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        asset.SetBlendMode(BlendMode.Value);
        asset.SetCulling(Culling.Value);
        bool depthOffset = DepthOffsetSlope.Value != 0f || DepthOffsetUnits.Value != 0f;
        _generatedVariant = MaterialVariantSource.Apply(asset,
            MaterialVariantSource.Fresnel(BlendMode.Value, Culling.Value, DepthWrite.Value, DepthTest.Value, depthOffset),
            MaterialVariantSource.FresnelFile(BlendMode.Value, Culling.Value), _generatedVariant);
        asset.SetFloat("RenderQueue", RenderQueue.Value);

        asset.SetFloat("Exponent", FresnelExponent.Value);
        asset.SetFloat("GammaCurve", Gamma.Value);

        asset.SetColor("NearColor", FacingColor.Value);
        asset.SetColor("FarColor", EdgeColor.Value);
        asset.SetBool("UseVertexColor", UseVertexColor.Value);

        asset.SetTexture("NearTexture", FacingTexture.Target?.Asset!);
        asset.SetFloat2("NearTextureScale", FacingTiling.Value);
        asset.SetFloat2("NearTextureOffset", FacingTilingOffset.Value);

        asset.SetTexture("FarTexture", EdgeTexture.Target?.Asset!);
        asset.SetFloat2("FarTextureScale", EdgeTiling.Value);
        asset.SetFloat2("FarTextureOffset", EdgeTilingOffset.Value);

        asset.SetTexture("NormalMap", NormalTexture.Target?.Asset!);
        asset.SetFloat("NormalScale", NormalStrength.Value);

        asset.SetTexture("MaskTexture", MaskTexture.Target?.Asset!);
        asset.SetFloat2("MaskScale", MaskTiling.Value);
        asset.SetFloat2("MaskOffset", MaskTilingOffset.Value);
        asset.SetInt("MaskMode", (int)MaskMode.Value);

        asset.SetFloat("AlphaCutoff", AlphaCutoff.Value);

        asset.SetInt("VertexColorInterpolationSpace", (int)VertexColorSpace.Value);
        asset.SetBool("PolarMapping", PolarUV.Value);
        asset.SetFloat("PolarPower", PolarExponent.Value);
        asset.SetFloat("OffsetFactor", DepthOffsetSlope.Value);
        asset.SetFloat("OffsetUnits", DepthOffsetUnits.Value);
    }

    // FacingColor is the head-on colour, so it's the primary
    public override bool TryGetPrimaryColor(out colorHDR color)
    {
        color = FacingColor.Value;
        return true;
    }
}
