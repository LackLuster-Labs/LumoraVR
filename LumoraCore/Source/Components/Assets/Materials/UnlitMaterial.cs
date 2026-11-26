// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Core.Persistence;
using Lumora.Script;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Assets;

// v1 = Culling is honoured, older saves drew every unlit surface double sided, see TypeMigrations
[ComponentCategory("Assets/Materials")]
[SaveTypeVersion(1)]
public class UnlitMaterial : MaterialProvider, ICommonMaterial
{
    // TEXTURE TRANSFORM

    public readonly Sync<float2> TextureScale;

    public readonly Sync<float2> TextureOffset;

    // STEREO TEXTURE TRANSFORM

    // while on the per-eye pair REPLACES TextureScale/TextureOffset, no stacking
    // flat screen view index is always 0 so desktop shows the left eye -xlinka
    public readonly Sync<bool> StereoTextureTransform;

    public readonly Sync<float2> LeftEyeTextureScale;

    public readonly Sync<float2> LeftEyeTextureOffset;

    public readonly Sync<float2> RightEyeTextureScale;

    public readonly Sync<float2> RightEyeTextureOffset;

    // COLOR AND TEXTURE

    public readonly Sync<colorHDR> TintColor;

    public readonly AssetRef<TextureAsset> Texture;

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
    public readonly Sync<float2> MaskScale;
    public readonly Sync<float2> MaskOffset;
    public readonly Sync<MaskTextureMode> MaskMode;

    // vertex colour interpolation, Linear by default or sRGB for gradients that step evenly to the eye
    public readonly Sync<ColorProfile> VertexColorInterpolationSpace;

    // Auto follows the blend mode, plain unlit writes depth where opaque enough, additive never does
    public readonly Sync<ZWrite> ZWrite;

    // OFFSET TEXTURE
    public readonly AssetRef<TextureAsset> OffsetTexture;
    public readonly Sync<float2> OffsetMagnitude;
    public readonly Sync<float2> OffsetTextureScale;
    public readonly Sync<float2> OffsetTextureOffset;

    // POLAR MAPPING
    public readonly Sync<bool> PolarUVmapping;
    public readonly Sync<float> PolarPower;

    // shows a normal map as the colour it encodes, not raw texels
    public readonly Sync<bool> DecodeAsNormalMap;

    // BILLBOARDS
    // point mesh only, triangles draw nothing while this is on. BillboardSize is half extents before object scale
    public readonly Sync<bool> UseBillboardGeometry;
    public readonly Sync<bool> UsePerBillboardScale;
    public readonly Sync<bool> UsePerBillboardRotation;
    public readonly Sync<bool> UsePerBillboardUV;
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float2> BillboardSize;

    // DEPTH BIAS
    // negative pushes toward the camera, depth only
    public readonly Sync<float> OffsetFactor;
    public readonly Sync<float> OffsetUnits;

    // last update used a generated shader, not the shipped file
    private bool _generatedVariant;

    protected override MaterialType MaterialType => MaterialType.Unlit;

    // ICommonMaterial IMPLEMENTATION

    public colorHDR Color
    {
        get => TintColor.Value;
        set => TintColor.Value = value;
    }

    public IAssetProvider<TextureAsset> MainTexture
    {
        get => Texture.Target;
        set => Texture.Target = value;
    }

    public UnlitMaterial()
    {
        TextureScale = new Sync<float2>(this, float2.One);
        TextureOffset = new Sync<float2>(this, float2.Zero);

        StereoTextureTransform = new Sync<bool>(this, false);
        LeftEyeTextureScale = new Sync<float2>(this, float2.One);
        LeftEyeTextureOffset = new Sync<float2>(this, float2.Zero);
        RightEyeTextureScale = new Sync<float2>(this, float2.One);
        RightEyeTextureOffset = new Sync<float2>(this, float2.Zero);

        TintColor = new Sync<colorHDR>(this, colorHDR.White);
        Texture = new AssetRef<TextureAsset>(this);
        UseVertexColor = new Sync<bool>(this, false);

        BlendMode = new Sync<BlendMode>(this, Assets.BlendMode.Opaque);
        AlphaCutoff = new Sync<float>(this, 0.5f);
        Culling = new Sync<Culling>(this, Assets.Culling.Auto);
        RenderQueue = new Sync<int>(this, -1);

        // everything below defaults off or neutral so existing unlit content looks the same
        MaskTexture = new AssetRef<TextureAsset>(this);
        MaskScale = new Sync<float2>(this, float2.One);
        MaskOffset = new Sync<float2>(this, float2.Zero);
        MaskMode = new Sync<MaskTextureMode>(this, MaskTextureMode.MultiplyAlpha);
        VertexColorInterpolationSpace = new Sync<ColorProfile>(this, ColorProfile.Linear);
        ZWrite = new Sync<ZWrite>(this, Assets.ZWrite.Auto);
        OffsetTexture = new AssetRef<TextureAsset>(this);
        OffsetMagnitude = new Sync<float2>(this, float2.Zero);
        OffsetTextureScale = new Sync<float2>(this, float2.One);
        OffsetTextureOffset = new Sync<float2>(this, float2.Zero);
        PolarUVmapping = new Sync<bool>(this, false);
        PolarPower = new Sync<float>(this, 1f);
        DecodeAsNormalMap = new Sync<bool>(this, false);
        UseBillboardGeometry = new Sync<bool>(this, false);
        UsePerBillboardScale = new Sync<bool>(this, false);
        UsePerBillboardRotation = new Sync<bool>(this, false);
        UsePerBillboardUV = new Sync<bool>(this, false);
        BillboardSize = new Sync<float2>(this, float2.One * 0.005f);
        OffsetFactor = new Sync<float>(this, 0f);
        OffsetUnits = new Sync<float>(this, 0f);
        TextureUV = new Sync<TextureUVChannel>(this, TextureUVChannel.UV1);
    }

    public readonly Sync<TextureUVChannel> TextureUV;

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        var textureAsset = Texture.Asset;
        LumoraLogger.Debug($"UnlitMaterial.UpdateMaterial: Texture.Target={Texture.Target?.GetType().Name}, Texture.Asset={textureAsset?.GetType().Name}, HasHook={textureAsset?.Hook != null}");

        var culling = MaterialAsset.Resolve(Culling.Value, BlendMode.Value);
        asset.SetBlendMode(BlendMode.Value);
        asset.SetCulling(culling);
        bool depthOffset = OffsetFactor.Value != 0f || OffsetUnits.Value != 0f;
        _generatedVariant = MaterialVariantSource.Apply(asset,
            MaterialVariantSource.Unlit(BlendMode.Value, culling, ZWrite.Value, depthOffset, UseBillboardGeometry.Value),
            MaterialVariantSource.UnlitFile(BlendMode.Value, culling), _generatedVariant);
        asset.SetFloat("AlphaCutoff", AlphaCutoff.Value);
        asset.SetBool("UseVertexColor", UseVertexColor.Value);
        asset.SetInt("texture_uv", (int)TextureUV.Value);
        asset.SetFloat("RenderQueue", RenderQueue.Value);

        asset.SetFloat2("TextureScale", TextureScale.Value);
        asset.SetFloat2("TextureOffset", TextureOffset.Value);

        asset.SetBool("StereoTextureTransform", StereoTextureTransform.Value);
        asset.SetFloat2("LeftEyeTextureScale", LeftEyeTextureScale.Value);
        asset.SetFloat2("LeftEyeTextureOffset", LeftEyeTextureOffset.Value);
        asset.SetFloat2("RightEyeTextureScale", RightEyeTextureScale.Value);
        asset.SetFloat2("RightEyeTextureOffset", RightEyeTextureOffset.Value);

        asset.SetColor("TintColor", TintColor.Value);
        asset.SetTexture("Texture", textureAsset!);

        asset.SetTexture("MaskTexture", MaskTexture.Asset);
        asset.SetFloat2("MaskScale", MaskScale.Value);
        asset.SetFloat2("MaskOffset", MaskOffset.Value);
        asset.SetInt("MaskMode", (int)MaskMode.Value);
        asset.SetInt("VertexColorInterpolationSpace", (int)VertexColorInterpolationSpace.Value);

        asset.SetTexture("OffsetTexture", OffsetTexture.Asset);
        asset.SetFloat2("OffsetMagnitude", OffsetMagnitude.Value);
        asset.SetFloat2("OffsetTextureScale", OffsetTextureScale.Value);
        asset.SetFloat2("OffsetTextureOffset", OffsetTextureOffset.Value);

        asset.SetBool("PolarMapping", PolarUVmapping.Value);
        asset.SetFloat("PolarPower", PolarPower.Value);
        asset.SetBool("DecodeAsNormalMap", DecodeAsNormalMap.Value);

        asset.SetBool("UsePerBillboardScale", UsePerBillboardScale.Value);
        asset.SetBool("UsePerBillboardRotation", UsePerBillboardRotation.Value);
        asset.SetBool("UsePerBillboardUv", UsePerBillboardUV.Value);
        asset.SetFloat2("BillboardSize", BillboardSize.Value);

        asset.SetFloat("OffsetFactor", OffsetFactor.Value);
        asset.SetFloat("OffsetUnits", OffsetUnits.Value);
    }
}

