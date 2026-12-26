// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Assets;

[ComponentCategory("Assets/Materials/Unlit")]
public class UnlitProximityMaterial : MaterialProvider
{
    [Group("Area")]
    public readonly Sync<bool> LocalSpace;
    [Quantity(typeof(DistanceKind))]
    [OldName("Point")]
    public readonly Sync<float3> Center;
    [Quantity(typeof(DistanceKind))]
    [OldName("Distance")]
    public readonly Sync<float> Radius;
    [Quantity(typeof(DistanceKind))]
    [OldName("TransitionRange")]
    public readonly Sync<float> FadeWidth;

    [Group("Inside")]
    [OldName("NearTexture")]
    public readonly AssetRef<TextureAsset> InsideTexture;
    [OldName("NearTextureScale")]
    public readonly Sync<float2> InsideTiling;
    [OldName("NearTextureOffset")]
    public readonly Sync<float2> InsideTilingOffset;
    [OldName("NearColor")]
    public readonly Sync<colorHDR> InsideColor;

    [Group("Outside")]
    [OldName("FarTexture")]
    public readonly AssetRef<TextureAsset> OutsideTexture;
    [OldName("FarTextureScale")]
    public readonly Sync<float2> OutsideTiling;
    [OldName("FarTextureOffset")]
    public readonly Sync<float2> OutsideTilingOffset;
    [OldName("FarColor")]
    public readonly Sync<colorHDR> OutsideColor;

    [Group("Rendering")]
    public readonly Sync<BlendMode> BlendMode;
    // Cutout blend only
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> AlphaCutoff;
    public readonly Sync<Culling> Culling;
    [OldName("ZWrite")]
    public readonly Sync<ZWrite> DepthWrite;
    // depth bias, negative pulls toward the camera in depth only
    [OldName("OffsetFactor")]
    public readonly Sync<float> DepthOffsetSlope;
    [OldName("OffsetUnits")]
    public readonly Sync<float> DepthOffsetUnits;
    // -1 = default
    public readonly Sync<int> RenderQueue;

    private const string ShippedFile = "res://Shaders/Mat_UnlitDistanceLerp.gdshader";
    private (BlendMode, ZWrite, Culling, bool) _state;
    private bool _stateSet;
    private string? _source;

    protected override MaterialType MaterialType => MaterialType.NamedShader;

    public UnlitProximityMaterial()
    {
        LocalSpace = new Sync<bool>(this, false);
        Center = new Sync<float3>(this, float3.Zero);
        Radius = new Sync<float>(this, 2f);
        FadeWidth = new Sync<float>(this, 0.2f);

        InsideTexture = new AssetRef<TextureAsset>(this);
        InsideTiling = new Sync<float2>(this, float2.One);
        InsideTilingOffset = new Sync<float2>(this, float2.Zero);
        InsideColor = new Sync<colorHDR>(this, colorHDR.White);

        OutsideTexture = new AssetRef<TextureAsset>(this);
        OutsideTiling = new Sync<float2>(this, float2.One);
        OutsideTilingOffset = new Sync<float2>(this, float2.Zero);
        OutsideColor = new Sync<colorHDR>(this, colorHDR.Black);

        BlendMode = new Sync<BlendMode>(this, Assets.BlendMode.Opaque);
        AlphaCutoff = new Sync<float>(this, 0.5f);
        Culling = new Sync<Culling>(this, Assets.Culling.Back);
        DepthWrite = new Sync<ZWrite>(this, Assets.ZWrite.Auto);
        DepthOffsetSlope = new Sync<float>(this, 0f);
        DepthOffsetUnits = new Sync<float>(this, 0f);
        RenderQueue = new Sync<int>(this, -1);
    }

    public override bool TryGetPrimaryColor(out colorHDR color)
    {
        color = InsideColor.Value;
        return true;
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        bool depthOffset = DepthOffsetSlope.Value != 0f || DepthOffsetUnits.Value != 0f;
        var state = (BlendMode.Value, DepthWrite.Value, Culling.Value, depthOffset);
        if (!_stateSet || state != _state)
        {
            _stateSet = true;
            _state = state;
            _source = state == (Assets.BlendMode.Opaque, Assets.ZWrite.Auto, Assets.Culling.Back, false)
                ? null
                : SpecialMaterialSource.Unlit("UnlitDistanceLerp_Core", BlendMode.Value, DepthWrite.Value, ZTest.LessOrEqual,
                    Culling.Value, depthOffset);
        }
        SpecialMaterialSource.Wear(asset, _source, ShippedFile);
        asset.SetBlendMode(BlendMode.Value);
        asset.SetCulling(Culling.Value);
        asset.SetFloat("RenderQueue", RenderQueue.Value);
        asset.SetFloat("AlphaCutoff", AlphaCutoff.Value);
        asset.SetFloat("OffsetFactor", DepthOffsetSlope.Value);
        asset.SetFloat("OffsetUnits", DepthOffsetUnits.Value);

        asset.SetBool("LocalSpace", LocalSpace.Value);
        asset.SetFloat3("LerpPoint", Center.Value);
        asset.SetFloat("LerpDistance", Radius.Value);
        asset.SetFloat("TransitionRange", FadeWidth.Value);

        asset.SetTexture("NearTexture", InsideTexture.Asset);
        asset.SetFloat2("NearTextureScale", InsideTiling.Value);
        asset.SetFloat2("NearTextureOffset", InsideTilingOffset.Value);
        asset.SetColor("NearColor", InsideColor.Value);

        asset.SetTexture("FarTexture", OutsideTexture.Asset);
        asset.SetFloat2("FarTextureScale", OutsideTiling.Value);
        asset.SetFloat2("FarTextureOffset", OutsideTilingOffset.Value);
        asset.SetColor("FarColor", OutsideColor.Value);
    }
}
