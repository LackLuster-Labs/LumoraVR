// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Core.Persistence;
using Lumora.Script;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Assets;

// v1 = Culling is honoured, older saves drew every unlit surface double sided, see TypeMigrations
[ComponentCategory("Assets/Materials/Unlit")]
[SaveTypeVersion(1)]
public class UnlitMaterial : MaterialProvider, ICommonMaterial
{
    // TEXTURE TRANSFORM

    [OldName("TextureScale")]
    public readonly Sync<float2> Tiling;

    [OldName("TextureOffset")]
    public readonly Sync<float2> TilingOffset;

    // STEREO TEXTURE TRANSFORM

    // while on the per-eye pair REPLACES Tiling/TilingOffset, no stacking
    // flat screen view index is always 0 so desktop shows the left eye -xlinka
    [OldName("StereoTextureTransform")]
    public readonly Sync<bool> SeparateRightEye;

    [OldName("LeftEyeTextureScale")]
    public readonly Sync<float2> LeftEyeTiling;

    [OldName("LeftEyeTextureOffset")]
    public readonly Sync<float2> LeftEyeTilingOffset;

    [OldName("RightEyeTextureScale")]
    public readonly Sync<float2> RightEyeTiling;

    [OldName("RightEyeTextureOffset")]
    public readonly Sync<float2> RightEyeTilingOffset;

    // COLOR AND TEXTURE

    [OldName("TintColor")]
    public readonly Sync<colorHDR> BaseColor;

    [OldName("Texture")]
    public readonly AssetRef<TextureAsset> BaseTexture;

    public readonly Sync<bool> UseVertexColor;

    // BLEND SETTINGS

    public readonly Sync<BlendMode> BlendMode;

    // used by Cutout blend mode
    public readonly Sync<float> AlphaCutoff;

    // Auto is the default, one sided for opaque and cutout, double sided when blended
    public readonly Sync<Culling> Culling;

    // -1 = default
    public readonly Sync<int> RenderQueue;

    // MASK
    public readonly AssetRef<TextureAsset> MaskTexture;
    [OldName("MaskScale")]
    public readonly Sync<float2> MaskTiling;
    [OldName("MaskOffset")]
    public readonly Sync<float2> MaskTilingOffset;
    public readonly Sync<MaskTextureMode> MaskMode;

    // vertex colour interpolation, Linear by default or sRGB for gradients that step evenly to the eye
    [OldName("VertexColorInterpolationSpace")]
    public readonly Sync<ColorProfile> VertexColorSpace;

    // Auto follows the blend mode, plain unlit writes depth where opaque enough, additive never does
    [OldName("ZWrite")]
    public readonly Sync<ZWrite> DepthWrite;

    // OFFSET TEXTURE
    [OldName("OffsetTexture")]
    public readonly AssetRef<TextureAsset> WarpTexture;
    [OldName("OffsetMagnitude")]
    public readonly Sync<float2> WarpStrength;
    [OldName("OffsetTextureScale")]
    public readonly Sync<float2> WarpTiling;
    [OldName("OffsetTextureOffset")]
    public readonly Sync<float2> WarpTilingOffset;

    // POLAR MAPPING
    [OldName("PolarUVmapping")]
    public readonly Sync<bool> PolarUV;
    [OldName("PolarPower")]
    public readonly Sync<float> PolarExponent;

    // shows a normal map as the colour it encodes, not raw texels
    [OldName("DecodeAsNormalMap")]
    public readonly Sync<bool> TextureIsNormalMap;

    // BILLBOARDS
    // point mesh only, triangles draw nothing while this is on. BillboardSize is half extents before object scale
    [OldName("UseBillboardGeometry")]
    public readonly Sync<bool> Billboard;
    [OldName("UsePerBillboardScale")]
    public readonly Sync<bool> BillboardScaleFromMesh;
    [OldName("UsePerBillboardRotation")]
    public readonly Sync<bool> BillboardRotationFromMesh;
    [OldName("UsePerBillboardUV")]
    public readonly Sync<bool> BillboardUVFromMesh;
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float2> BillboardSize;

    // DEPTH BIAS
    // negative pushes toward the camera, depth only
    [OldName("OffsetFactor")]
    public readonly Sync<float> DepthOffsetSlope;
    [OldName("OffsetUnits")]
    public readonly Sync<float> DepthOffsetUnits;

    // last update used a generated shader, not the shipped file
    private bool _generatedVariant;

    protected override MaterialType MaterialType => MaterialType.Unlit;

    // ICommonMaterial IMPLEMENTATION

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

    public UnlitMaterial()
    {
        Tiling = new Sync<float2>(this, float2.One);
        TilingOffset = new Sync<float2>(this, float2.Zero);

        SeparateRightEye = new Sync<bool>(this, false);
        LeftEyeTiling = new Sync<float2>(this, float2.One);
        LeftEyeTilingOffset = new Sync<float2>(this, float2.Zero);
        RightEyeTiling = new Sync<float2>(this, float2.One);
        RightEyeTilingOffset = new Sync<float2>(this, float2.Zero);

        BaseColor = new Sync<colorHDR>(this, colorHDR.White);
        BaseTexture = new AssetRef<TextureAsset>(this);
        UseVertexColor = new Sync<bool>(this, false);

        BlendMode = new Sync<BlendMode>(this, Assets.BlendMode.Opaque);
        AlphaCutoff = new Sync<float>(this, 0.5f);
        Culling = new Sync<Culling>(this, Assets.Culling.Auto);
        RenderQueue = new Sync<int>(this, -1);

        // everything below defaults off or neutral so existing unlit content looks the same
        MaskTexture = new AssetRef<TextureAsset>(this);
        MaskTiling = new Sync<float2>(this, float2.One);
        MaskTilingOffset = new Sync<float2>(this, float2.Zero);
        MaskMode = new Sync<MaskTextureMode>(this, MaskTextureMode.MultiplyAlpha);
        VertexColorSpace = new Sync<ColorProfile>(this, ColorProfile.Linear);
        DepthWrite = new Sync<ZWrite>(this, Assets.ZWrite.Auto);
        WarpTexture = new AssetRef<TextureAsset>(this);
        WarpStrength = new Sync<float2>(this, float2.Zero);
        WarpTiling = new Sync<float2>(this, float2.One);
        WarpTilingOffset = new Sync<float2>(this, float2.Zero);
        PolarUV = new Sync<bool>(this, false);
        PolarExponent = new Sync<float>(this, 1f);
        TextureIsNormalMap = new Sync<bool>(this, false);
        Billboard = new Sync<bool>(this, false);
        BillboardScaleFromMesh = new Sync<bool>(this, false);
        BillboardRotationFromMesh = new Sync<bool>(this, false);
        BillboardUVFromMesh = new Sync<bool>(this, false);
        BillboardSize = new Sync<float2>(this, float2.One * 0.005f);
        DepthOffsetSlope = new Sync<float>(this, 0f);
        DepthOffsetUnits = new Sync<float>(this, 0f);
        BaseUV = new Sync<TextureUVChannel>(this, TextureUVChannel.UV1);
    }

    [OldName("TextureUV")]
    public readonly Sync<TextureUVChannel> BaseUV;

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        var textureAsset = BaseTexture.Asset;
        LumoraLogger.Debug($"UnlitMaterial.UpdateMaterial: Texture.Target={BaseTexture.Target?.GetType().Name}, Texture.Asset={textureAsset?.GetType().Name}, HasHook={textureAsset?.Hook != null}");

        var culling = MaterialAsset.Resolve(Culling.Value, BlendMode.Value);
        asset.SetBlendMode(BlendMode.Value);
        asset.SetCulling(culling);
        bool depthOffset = DepthOffsetSlope.Value != 0f || DepthOffsetUnits.Value != 0f;
        _generatedVariant = MaterialVariantSource.Apply(asset,
            MaterialVariantSource.Unlit(BlendMode.Value, culling, DepthWrite.Value, depthOffset, Billboard.Value),
            MaterialVariantSource.UnlitFile(BlendMode.Value, culling), _generatedVariant);
        asset.SetFloat("AlphaCutoff", AlphaCutoff.Value);
        asset.SetBool("UseVertexColor", UseVertexColor.Value);
        asset.SetInt("texture_uv", (int)BaseUV.Value);
        asset.SetFloat("RenderQueue", RenderQueue.Value);

        asset.SetFloat2("TextureScale", Tiling.Value);
        asset.SetFloat2("TextureOffset", TilingOffset.Value);

        asset.SetBool("StereoTextureTransform", SeparateRightEye.Value);
        asset.SetFloat2("LeftEyeTextureScale", LeftEyeTiling.Value);
        asset.SetFloat2("LeftEyeTextureOffset", LeftEyeTilingOffset.Value);
        asset.SetFloat2("RightEyeTextureScale", RightEyeTiling.Value);
        asset.SetFloat2("RightEyeTextureOffset", RightEyeTilingOffset.Value);

        asset.SetColor("TintColor", BaseColor.Value);
        asset.SetTexture("Texture", textureAsset!);

        asset.SetTexture("MaskTexture", MaskTexture.Asset);
        asset.SetFloat2("MaskScale", MaskTiling.Value);
        asset.SetFloat2("MaskOffset", MaskTilingOffset.Value);
        asset.SetInt("MaskMode", (int)MaskMode.Value);
        asset.SetInt("VertexColorInterpolationSpace", (int)VertexColorSpace.Value);

        asset.SetTexture("OffsetTexture", WarpTexture.Asset);
        asset.SetFloat2("OffsetMagnitude", WarpStrength.Value);
        asset.SetFloat2("OffsetTextureScale", WarpTiling.Value);
        asset.SetFloat2("OffsetTextureOffset", WarpTilingOffset.Value);

        asset.SetBool("PolarMapping", PolarUV.Value);
        asset.SetFloat("PolarPower", PolarExponent.Value);
        asset.SetBool("DecodeAsNormalMap", TextureIsNormalMap.Value);

        asset.SetBool("UsePerBillboardScale", BillboardScaleFromMesh.Value);
        asset.SetBool("UsePerBillboardRotation", BillboardRotationFromMesh.Value);
        asset.SetBool("UsePerBillboardUv", BillboardUVFromMesh.Value);
        asset.SetFloat2("BillboardSize", BillboardSize.Value);

        asset.SetFloat("OffsetFactor", DepthOffsetSlope.Value);
        asset.SetFloat("OffsetUnits", DepthOffsetUnits.Value);
    }
}

