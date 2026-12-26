// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Assets;

[ComponentCategory("Assets/Materials/Sky")]
public class PanoramaMaterial : MaterialProvider, ISkyboxMaterial
{
    [Group("Picture")]
    [OldName("Texture")]
    public readonly AssetRef<TextureAsset> BaseTexture;
    [OldName("SecondaryTexture")]
    public readonly AssetRef<TextureAsset> SecondTexture;
    public readonly AssetRef<CubemapAsset> Cubemap;
    [OldName("SecondaryCubemap")]
    public readonly AssetRef<CubemapAsset> SecondCubemap;
    // null = mip by screen footprint, set pins one level
    [OldName("CubemapLOD")]
    public readonly Sync<float?> CubemapLevel;
    [Range(0f, 1f, "0.00")]
    [OldName("TextureLerp")]
    public readonly Sync<float> Crossfade;
    [OldName("TextureScale")]
    public readonly Sync<float2> Tiling;
    [OldName("TextureOffset")]
    public readonly Sync<float2> TilingOffset;

    // stereo panorama, right eye samples its own window of the same texture
    [OldName("StereoTextureTransform")]
    public readonly Sync<bool> SeparateRightEye;
    [OldName("RightEyeTextureScale")]
    public readonly Sync<float2> RightEyeTiling;
    [OldName("RightEyeTextureOffset")]
    public readonly Sync<float2> RightEyeTilingOffset;

    [Group("Projection")]
    [OldName("Projection")]
    public readonly Sync<PanoramaMapping> Mapping;
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float2> FieldOfView;
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    [OldName("AngleOffset")]
    public readonly Sync<float2> LookOffset;
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    [OldName("PerspectiveFieldOfView")]
    public readonly Sync<float2> CameraFieldOfView;
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    [OldName("PerspectiveAngleOffset")]
    public readonly Sync<float2> CameraLookOffset;
    [OldName("OutsideMode")]
    public readonly Sync<PanoramaOutside> OutsideFill;
    public readonly Sync<colorHDR> OutsideColor;

    [Group("Colour")]
    public readonly Sync<colorHDR> Tint;
    public readonly Sync<float> Exposure;
    public readonly Sync<float> Gamma;
    [OldName("MaxIntensity")]
    public readonly Sync<float?> BrightnessCap;
    public readonly AssetRef<TextureAsset> TintTexture;
    [OldName("TintTextureScale")]
    public readonly Sync<float2> TintTiling;
    [OldName("TintTextureOffset")]
    public readonly Sync<float2> TintTilingOffset;
    [OldName("TintTextureMode")]
    public readonly Sync<PanoramaTintMode> TintMode;
    [OldName("Tint0")]
    public readonly Sync<colorHDR> TintA;
    [OldName("Tint1")]
    public readonly Sync<colorHDR> TintB;

    // bends the lookup direction by the textures red/green, WarpStrength degrees at full strength, WarpMask
    // scales it per direction for heat haze or wobbly portals
    [Group("Distortion")]
    [OldName("OffsetTexture")]
    public readonly AssetRef<TextureAsset> WarpTexture;
    [OldName("OffsetMask")]
    public readonly AssetRef<TextureAsset> WarpMask;
    [OldName("OffsetTextureScale")]
    public readonly Sync<float2> WarpTiling;
    [OldName("OffsetTextureOffset")]
    public readonly Sync<float2> WarpTilingOffset;
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    [OldName("OffsetMagnitude")]
    public readonly Sync<float2> WarpStrength;

    [Group("Rendering")]
    public readonly Sync<BlendMode> BlendMode;
    public readonly Sync<Culling> Culling;
    [OldName("ZWrite")]
    public readonly Sync<ZWrite> DepthWrite;
    public readonly Sync<int> RenderQueue;

    protected override MaterialType MaterialType => MaterialType.Panorama;

    public PanoramaMaterial()
    {
        BaseTexture = new AssetRef<TextureAsset>(this);
        SecondTexture = new AssetRef<TextureAsset>(this);
        Cubemap = new AssetRef<CubemapAsset>(this);
        SecondCubemap = new AssetRef<CubemapAsset>(this);
        CubemapLevel = new Sync<float?>(this, null);
        Crossfade = new Sync<float>(this, 0f);
        Tiling = new Sync<float2>(this, float2.One);
        TilingOffset = new Sync<float2>(this, float2.Zero);

        SeparateRightEye = new Sync<bool>(this, false);
        RightEyeTiling = new Sync<float2>(this, float2.One);
        RightEyeTilingOffset = new Sync<float2>(this, float2.Zero);

        Mapping = new Sync<PanoramaMapping>(this, PanoramaMapping.View);
        FieldOfView = new Sync<float2>(this, new float2(360f, 180f));
        LookOffset = new Sync<float2>(this, float2.Zero);
        CameraFieldOfView = new Sync<float2>(this, new float2(45f, 45f));
        CameraLookOffset = new Sync<float2>(this, float2.Zero);
        OutsideFill = new Sync<PanoramaOutside>(this, PanoramaOutside.Clip);
        OutsideColor = new Sync<colorHDR>(this, colorHDR.Black);

        Tint = new Sync<colorHDR>(this, colorHDR.White);
        Exposure = new Sync<float>(this, 1f);
        Gamma = new Sync<float>(this, 1f);
        BrightnessCap = new Sync<float?>(this, null);
        TintTexture = new AssetRef<TextureAsset>(this);
        TintTiling = new Sync<float2>(this, float2.One);
        TintTilingOffset = new Sync<float2>(this, float2.Zero);
        TintMode = new Sync<PanoramaTintMode>(this, PanoramaTintMode.Direct);
        TintA = new Sync<colorHDR>(this, colorHDR.Transparent);
        TintB = new Sync<colorHDR>(this, colorHDR.Transparent);

        WarpTexture = new AssetRef<TextureAsset>(this);
        WarpMask = new AssetRef<TextureAsset>(this);
        WarpTiling = new Sync<float2>(this, float2.One);
        WarpTilingOffset = new Sync<float2>(this, float2.Zero);
        WarpStrength = new Sync<float2>(this, float2.One);

        // viewed from inside, so cull front faces
        BlendMode = new Sync<BlendMode>(this, Assets.BlendMode.Alpha);
        Culling = new Sync<Culling>(this, Assets.Culling.Front);
        DepthWrite = new Sync<ZWrite>(this, Assets.ZWrite.On);
        RenderQueue = new Sync<int>(this, -1);
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        const float radians = MathF.PI / 180f;
        var blend = BlendMode.Value;

        asset.SetBlendMode(blend);
        asset.SetCulling(Culling.Value);
        asset.SetBool("DepthWrite", DepthWrite.Value == Assets.ZWrite.On
            || (DepthWrite.Value == Assets.ZWrite.Auto && blend is Assets.BlendMode.Opaque or Assets.BlendMode.Cutout));

        asset.SetInt("ProjectionMode", (int)Mapping.Value);
        var fov = FieldOfView.Value;
        var angle = LookOffset.Value;
        asset.SetFloat4("FieldOfView", new float4(fov.x, fov.y, angle.x, angle.y) * radians);
        var perspectiveFov = CameraFieldOfView.Value;
        var perspectiveAngle = CameraLookOffset.Value;
        asset.SetFloat4("PerspectiveFov", new float4(perspectiveFov.x, perspectiveFov.y, perspectiveAngle.x, perspectiveAngle.y) * radians);
        asset.SetInt("OutsideMode", (int)OutsideFill.Value);
        asset.SetColor("OutsideColor", OutsideColor.Value);

        asset.SetTexture("MainTexture", BaseTexture.Asset);
        asset.SetTexture("SecondTexture", SecondTexture.Asset);
        asset.SetBool("SecondaryBlend", SecondTexture.Target != null || Crossfade.Value != 0f);
        asset.SetFloat("TextureLerp", Crossfade.Value);

        asset.SetBool("UseCubemap", Cubemap.Target != null || SecondCubemap.Target != null);
        asset.SetBool("UseSecondCube", SecondCubemap.Target != null);
        asset.SetCubemap("MainCube", Cubemap.Asset);
        asset.SetCubemap("SecondCube", SecondCubemap.Asset);
        asset.SetBool("UseCubeLod", CubemapLevel.Value.HasValue);
        asset.SetFloat("CubeLod", CubemapLevel.Value ?? 0f);

        asset.SetFloat4("MainTextureTransform", Transform(Tiling.Value, TilingOffset.Value));
        asset.SetBool("StereoTextureTransform", SeparateRightEye.Value);
        asset.SetFloat4("RightEyeTransform", Transform(RightEyeTiling.Value, RightEyeTilingOffset.Value));

        asset.SetColor("Tint", Tint.Value);
        asset.SetFloat("Exposure", Exposure.Value);
        asset.SetFloat("Gamma", Gamma.Value);
        asset.SetBool("ClampIntensity", BrightnessCap.Value.HasValue);
        asset.SetFloat("MaxIntensity", BrightnessCap.Value ?? 0f);

        asset.SetTexture("TintTexture", TintTexture.Asset);
        asset.SetInt("TintTextureMode", (int)TintMode.Value);
        asset.SetFloat4("TintTextureTransform", Transform(TintTiling.Value, TintTilingOffset.Value));
        asset.SetColor("Tint0", TintA.Value);
        asset.SetColor("Tint1", TintB.Value);

        asset.SetTexture("OffsetTexture", WarpTexture.Asset);
        asset.SetTexture("OffsetMaskTexture", WarpMask.Asset);
        asset.SetFloat4("OffsetTextureTransform", Transform(WarpTiling.Value, WarpTilingOffset.Value));
        asset.SetFloat2("OffsetMagnitude", WarpStrength.Value * radians);

        asset.SetFloat("RenderQueue", RenderQueue.Value);
    }

    private static float4 Transform(float2 scale, float2 offset) => new(scale.x, scale.y, offset.x, offset.y);

    public override bool PrimaryColorIsTextured => BaseTexture.Target != null || Cubemap.Target != null;

    public override bool TryGetPrimaryColor(out colorHDR color)
    {
        color = Tint.Value;
        return true;
    }
}
