// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

// MirrorSampling flips screen-projected mirror captures horizontally
// glass-aligned UV captures and portals need no flip. CameraPortal keeps both sampling flags in step
[ComponentCategory("Assets/Materials/Special")]
public class ReflectionMaterial : MaterialProvider
{
    public readonly AssetRef<TextureAsset> ReflectionTexture;

    public readonly AssetRef<TextureAsset> NormalMap;
    public readonly Sync<float2> NormalMapScale;
    public readonly Sync<float2> NormalMapOffset;

    [Range(0f, 2f, "0.00")]
    public readonly Sync<float> Distort;

    public readonly Sync<colorHDR> TintColor;

    public readonly Sync<BlendMode> BlendMode;

    [Range(0f, 1f, "0.##")]
    public readonly Sync<float> AlphaCutoff;

    public readonly Sync<Culling> Culling;

    public readonly Sync<float> OffsetFactor;
    public readonly Sync<float> OffsetUnits;

    public readonly Sync<int> RenderQueue;

    public readonly Sync<bool> MirrorSampling;
    public readonly Sync<bool> SurfaceUVSampling;

    protected override MaterialType MaterialType => MaterialType.Reflection;

    public ReflectionMaterial()
    {
        ReflectionTexture = new AssetRef<TextureAsset>(this);

        NormalMap = new AssetRef<TextureAsset>(this);
        NormalMapScale = new Sync<float2>(this, float2.One);
        NormalMapOffset = new Sync<float2>(this, float2.Zero);

        Distort = new Sync<float>(this, 0f);
        TintColor = new Sync<colorHDR>(this, colorHDR.White);

        BlendMode = new Sync<BlendMode>(this, Assets.BlendMode.Opaque);
        AlphaCutoff = new Sync<float>(this, 0.5f);
        Culling = new Sync<Culling>(this, Assets.Culling.Back);

        OffsetFactor = new Sync<float>(this, 0f);
        OffsetUnits = new Sync<float>(this, 0f);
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
            MaterialVariantSource.Reflection(BlendMode.Value, Culling.Value, OffsetFactor.Value != 0f || OffsetUnits.Value != 0f),
            MaterialVariantSource.ReflectionFile(BlendMode.Value, Culling.Value), _generatedVariant);

        asset.SetTexture("ReflectionTexture", ReflectionTexture.Target?.Asset!);

        asset.SetTexture("NormalMap", NormalMap.Target?.Asset!);
        asset.SetFloat2("NormalMapScale", NormalMapScale.Value);
        asset.SetFloat2("NormalMapOffset", NormalMapOffset.Value);
        asset.SetFloat("Distort", Distort.Value);

        asset.SetColor("TintColor", TintColor.Value);
        asset.SetFloat("AlphaCutoff", AlphaCutoff.Value);
        asset.SetBool("MirrorSampling", MirrorSampling.Value);
        asset.SetBool("SurfaceUvSampling", SurfaceUVSampling.Value);

        asset.SetFloat("OffsetFactor", OffsetFactor.Value);
        asset.SetFloat("OffsetUnits", OffsetUnits.Value);
        asset.SetFloat("RenderQueue", RenderQueue.Value);
    }

    public override bool TryGetPrimaryColor(out colorHDR color)
    {
        color = TintColor.Value;
        return true;
    }
}
