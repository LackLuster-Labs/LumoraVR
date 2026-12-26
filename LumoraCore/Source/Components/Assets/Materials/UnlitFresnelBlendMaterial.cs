// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

[ComponentCategory("Assets/Materials/Unlit")]
public class UnlitFresnelBlendMaterial : MaterialProvider, ICommonMaterial
{
    [Group("Blend")]
    [Range(0f, 1f, "0.00")]
    [OldName("Lerp")]
    public readonly Sync<float> Blend;

    // read off the red channel and multiplied in on top of the scalar Blend
    [Group("Blend")]
    [OldName("LerpTexture")]
    public readonly AssetRef<TextureAsset> BlendTexture;

    [Group("Blend")]
    [OldName("LerpTextureScale")]
    public readonly Sync<float2> BlendTiling;

    [Group("Blend")]
    [OldName("LerpTextureOffset")]
    public readonly Sync<float2> BlendTilingOffset;

    [Group("A")]
    [OldName("NearColor0")]
    public readonly Sync<colorHDR> FacingColorA;

    [Group("A")]
    [OldName("FarColor0")]
    public readonly Sync<colorHDR> EdgeColorA;

    [Group("A")]
    [OldName("NearTexture0")]
    public readonly AssetRef<TextureAsset> FacingTextureA;

    [Group("A")]
    [OldName("FarTexture0")]
    public readonly AssetRef<TextureAsset> EdgeTextureA;

    [Group("A")]
    [Range(0.1f, 16f, "0.00")]
    [OldName("Exponent0")]
    public readonly Sync<float> FresnelExponentA;

    [Group("B")]
    [OldName("NearColor1")]
    public readonly Sync<colorHDR> FacingColorB;

    [Group("B")]
    [OldName("FarColor1")]
    public readonly Sync<colorHDR> EdgeColorB;

    [Group("B")]
    [OldName("NearTexture1")]
    public readonly AssetRef<TextureAsset> FacingTextureB;

    [Group("B")]
    [OldName("FarTexture1")]
    public readonly AssetRef<TextureAsset> EdgeTextureB;

    [Group("B")]
    [Range(0.1f, 16f, "0.00")]
    [OldName("Exponent1")]
    public readonly Sync<float> FresnelExponentB;

    [Group("Rendering")]
    [OldName("TextureScale")]
    public readonly Sync<float2> Tiling;

    [Group("Rendering")]
    [OldName("TextureOffset")]
    public readonly Sync<float2> TilingOffset;

    [Group("Rendering")]
    public readonly Sync<bool> UseVertexColor;

    [Group("Rendering")]
    public readonly Sync<int> RenderQueue;

    // lerp texture in polar UV around the UV square centre, angle on U, radius on V, own scale and offset
    // power bends the radius
    [Group("Blend")]
    [OldName("LerpTexturePolarUV")]
    public readonly Sync<bool> BlendPolarUV;
    [Group("Blend")]
    [OldName("LerpTexturePolarPower")]
    public readonly Sync<float> BlendPolarExponent;

    // bends both sets' falloff after the exponent
    [Group("Rendering")]
    [OldName("GammaCurve")]
    public readonly Sync<float> Gamma;
    [Group("A")]
    [OldName("NormalMap0")]
    public readonly AssetRef<TextureAsset> NormalTextureA;
    [Group("B")]
    [OldName("NormalMap1")]
    public readonly AssetRef<TextureAsset> NormalTextureB;

    // defaults = shipped state, blended with a depth pre-pass, back faces culled
    // Opaque and Cutout stay in the opaque pass, Auto writes depth there and through the pre-pass when blended, except
    // additive and multiply which get none
    [Group("Rendering")]
    public readonly Sync<BlendMode> BlendMode;
    [Group("Rendering")]
    public readonly Sync<Culling> Culling;
    [Group("Rendering")]
    [OldName("ZWrite")]
    public readonly Sync<ZWrite> DepthWrite;
    // depth bias, negative toward the camera, positive away, depth only
    [Group("Rendering")]
    [OldName("OffsetFactor")]
    public readonly Sync<float> DepthOffsetSlope;
    [Group("Rendering")]
    [OldName("OffsetUnits")]
    public readonly Sync<float> DepthOffsetUnits;

    // last update swapped the shipped file for a generated shader
    private bool _generatedVariant;

    protected override MaterialType MaterialType => MaterialType.FresnelBlend;

    public colorHDR Color
    {
        get => FacingColorA.Value;
        set => FacingColorA.Value = value;
    }

    public IAssetProvider<TextureAsset> MainTexture
    {
        get => FacingTextureA.Target;
        set => FacingTextureA.Target = value;
    }

    public UnlitFresnelBlendMaterial()
    {
        Blend = new Sync<float>(this, 0f);
        BlendTexture = new AssetRef<TextureAsset>(this);
        BlendTiling = new Sync<float2>(this, float2.One);
        BlendTilingOffset = new Sync<float2>(this, float2.Zero);

        FacingColorA = new Sync<colorHDR>(this, colorHDR.White);
        EdgeColorA = new Sync<colorHDR>(this, colorHDR.Black);
        FacingTextureA = new AssetRef<TextureAsset>(this);
        EdgeTextureA = new AssetRef<TextureAsset>(this);
        FresnelExponentA = new Sync<float>(this, 1f);

        FacingColorB = new Sync<colorHDR>(this, new colorHDR(0.8f, 0.8f, 0.8f, 1f));
        EdgeColorB = new Sync<colorHDR>(this, new colorHDR(0.2f, 0.2f, 0.2f, 1f));
        FacingTextureB = new AssetRef<TextureAsset>(this);
        EdgeTextureB = new AssetRef<TextureAsset>(this);
        FresnelExponentB = new Sync<float>(this, 1f);

        Tiling = new Sync<float2>(this, float2.One);
        TilingOffset = new Sync<float2>(this, float2.Zero);
        UseVertexColor = new Sync<bool>(this, false);
        RenderQueue = new Sync<int>(this, -1);

        BlendPolarUV = new Sync<bool>(this, false);
        BlendPolarExponent = new Sync<float>(this, 1f);
        Gamma = new Sync<float>(this, 1f);
        NormalTextureA = new AssetRef<TextureAsset>(this);
        NormalTextureB = new AssetRef<TextureAsset>(this);
        BlendMode = new Sync<BlendMode>(this, Assets.BlendMode.Alpha);
        Culling = new Sync<Culling>(this, Assets.Culling.Back);
        DepthWrite = new Sync<ZWrite>(this, Assets.ZWrite.Auto);
        DepthOffsetSlope = new Sync<float>(this, 0f);
        DepthOffsetUnits = new Sync<float>(this, 0f);
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        asset.SetBlendMode(BlendMode.Value);
        asset.SetCulling(Culling.Value);
        bool depthOffset = DepthOffsetSlope.Value != 0f || DepthOffsetUnits.Value != 0f;
        _generatedVariant = MaterialVariantSource.Apply(asset,
            VariantSource(BlendMode.Value, Culling.Value, DepthWrite.Value, depthOffset), ShippedFile, _generatedVariant);

        asset.SetFloat("Lerp", Blend.Value);
        asset.SetBool("LerpTexturePolar", BlendPolarUV.Value);
        asset.SetFloat("LerpTexturePolarPower", BlendPolarExponent.Value);
        asset.SetFloat("GammaCurve", Gamma.Value);
        asset.SetTexture("NormalMap0", NormalTextureA.Asset);
        asset.SetBool("UseNormalMap0", NormalTextureA.Asset != null);
        asset.SetTexture("NormalMap1", NormalTextureB.Asset);
        asset.SetBool("UseNormalMap1", NormalTextureB.Asset != null);
        asset.SetFloat("OffsetFactor", DepthOffsetSlope.Value);
        asset.SetFloat("OffsetUnits", DepthOffsetUnits.Value);
        asset.SetTexture("LerpTexture", BlendTexture.Asset);
        asset.SetBool("UseLerpTexture", BlendTexture.Asset != null);
        asset.SetFloat2("LerpTextureScale", BlendTiling.Value);
        asset.SetFloat2("LerpTextureOffset", BlendTilingOffset.Value);

        asset.SetColor("NearColor0", FacingColorA.Value);
        asset.SetColor("FarColor0", EdgeColorA.Value);
        asset.SetTexture("NearTexture0", FacingTextureA.Asset);
        asset.SetBool("UseNearTexture0", FacingTextureA.Asset != null);
        asset.SetTexture("FarTexture0", EdgeTextureA.Asset);
        asset.SetBool("UseFarTexture0", EdgeTextureA.Asset != null);
        asset.SetFloat("Exponent0", FresnelExponentA.Value);

        asset.SetColor("NearColor1", FacingColorB.Value);
        asset.SetColor("FarColor1", EdgeColorB.Value);
        asset.SetTexture("NearTexture1", FacingTextureB.Asset);
        asset.SetBool("UseNearTexture1", FacingTextureB.Asset != null);
        asset.SetTexture("FarTexture1", EdgeTextureB.Asset);
        asset.SetBool("UseFarTexture1", EdgeTextureB.Asset != null);
        asset.SetFloat("Exponent1", FresnelExponentB.Value);

        asset.SetFloat2("TextureScale", Tiling.Value);
        asset.SetFloat2("TextureOffset", TilingOffset.Value);
        asset.SetBool("UseVertexColor", UseVertexColor.Value);
        asset.SetInt("RenderQueue", RenderQueue.Value);
    }

    private const string ShippedFile = "res://Shaders/Mat_FresnelLerp.gdshader";

    // null in the shipped state
    private static string? VariantSource(BlendMode blend, Culling culling, ZWrite zWrite, bool depthOffset)
    {
        bool blended = RenderModeText.IsBlended(blend);
        string auto = blend is Assets.BlendMode.Additive or Assets.BlendMode.Multiply ? "depth_draw_never"
            : blended ? "depth_prepass_alpha" : string.Empty;
        string depth = zWrite switch
        {
            Assets.ZWrite.On => "depth_draw_always",
            Assets.ZWrite.Off => "depth_draw_never",
            _ => auto,
        };
        if (blend is Assets.BlendMode.Alpha && depth == "depth_prepass_alpha" && culling == Assets.Culling.Back && !depthOffset)
            return null;

        var sb = new System.Text.StringBuilder("shader_type spatial;\nrender_mode unshaded, ");
        sb.Append(RenderModeText.Blend(blend));
        if (depth.Length > 0)
            sb.Append(", ").Append(depth);
        sb.Append(", ").Append(RenderModeText.Cull(culling)).Append(";\n");
        if (blended)
            sb.Append("#define TRANSPARENT_PASS\n");
        if (depthOffset)
            sb.Append("#define DEPTH_OFFSET\n");
        sb.Append("#include \"res://Shaders/FresnelLerp_Core.gdshaderinc\"\n");
        return sb.ToString();
    }
}
