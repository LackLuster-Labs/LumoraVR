// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

// MirrorSampling flips screen projected mirror captures horizontally, glass aligned UV captures and portals need no flip
// PlanarView keeps both sampling flags in step
[ComponentCategory("Assets/Materials/Effects")]
public class MirrorMaterial : MaterialProvider
{
    [OldName("ReflectionTexture")]
    public readonly AssetRef<TextureAsset> MirrorTexture;

    [OldName("NormalMap")]
    public readonly AssetRef<TextureAsset> NormalTexture;
    [OldName("NormalMapScale")]
    public readonly Sync<float2> NormalTiling;
    [OldName("NormalMapOffset")]
    public readonly Sync<float2> NormalTilingOffset;

    [Range(0f, 2f, "0.00")]
    [OldName("Distort")]
    public readonly Sync<float> DistortStrength;

    [OldName("TintColor")]
    public readonly Sync<colorHDR> Tint;

    public readonly Sync<BlendMode> BlendMode;

    [Range(0f, 1f, "0.##")]
    public readonly Sync<float> AlphaCutoff;

    public readonly Sync<Culling> Culling;

    [OldName("OffsetFactor")]
    public readonly Sync<float> DepthOffsetSlope;
    [OldName("OffsetUnits")]
    public readonly Sync<float> DepthOffsetUnits;

    public readonly Sync<int> RenderQueue;

    public readonly Sync<bool> MirrorSampling;
    public readonly Sync<bool> SurfaceUVSampling;

    protected override MaterialType MaterialType => MaterialType.Mirror;

    public MirrorMaterial()
    {
        MirrorTexture = new AssetRef<TextureAsset>(this);

        NormalTexture = new AssetRef<TextureAsset>(this);
        NormalTiling = new Sync<float2>(this, float2.One);
        NormalTilingOffset = new Sync<float2>(this, float2.Zero);

        DistortStrength = new Sync<float>(this, 0f);
        Tint = new Sync<colorHDR>(this, colorHDR.White);

        BlendMode = new Sync<BlendMode>(this, Assets.BlendMode.Opaque);
        AlphaCutoff = new Sync<float>(this, 0.5f);
        Culling = new Sync<Culling>(this, Assets.Culling.Back);

        DepthOffsetSlope = new Sync<float>(this, 0f);
        DepthOffsetUnits = new Sync<float>(this, 0f);
        RenderQueue = new Sync<int>(this, -1);

        MirrorSampling = new Sync<bool>(this, true);
        SurfaceUVSampling = new Sync<bool>(this, false);
    }

    private bool _generatedVariant;

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        asset.SetBlendMode(BlendMode.Value);
        asset.SetCulling(Culling.Value);
        _generatedVariant = MaterialVariantSource.Apply(asset,
            MaterialVariantSource.Reflection(BlendMode.Value, Culling.Value, DepthOffsetSlope.Value != 0f || DepthOffsetUnits.Value != 0f),
            MaterialVariantSource.ReflectionFile(BlendMode.Value, Culling.Value), _generatedVariant);

        asset.SetTexture("ReflectionTexture", MirrorTexture.Target?.Asset!);

        asset.SetTexture("NormalMap", NormalTexture.Target?.Asset!);
        asset.SetFloat2("NormalMapScale", NormalTiling.Value);
        asset.SetFloat2("NormalMapOffset", NormalTilingOffset.Value);
        asset.SetFloat("Distort", DistortStrength.Value);

        asset.SetColor("TintColor", Tint.Value);
        asset.SetFloat("AlphaCutoff", AlphaCutoff.Value);
        asset.SetBool("MirrorSampling", MirrorSampling.Value);
        asset.SetBool("SurfaceUvSampling", SurfaceUVSampling.Value);

        asset.SetFloat("OffsetFactor", DepthOffsetSlope.Value);
        asset.SetFloat("OffsetUnits", DepthOffsetUnits.Value);
        asset.SetFloat("RenderQueue", RenderQueue.Value);
    }

    public override bool TryGetPrimaryColor(out colorHDR color)
    {
        color = Tint.Value;
        return true;
    }
}
