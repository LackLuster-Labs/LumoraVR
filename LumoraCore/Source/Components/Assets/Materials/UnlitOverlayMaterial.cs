// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

[ComponentCategory("Assets/Materials/Unlit")]
public class UnlitOverlayMaterial : MaterialProvider, ICommonMaterial
{
    [OldName("Texture")]
    public readonly AssetRef<TextureAsset> BaseTexture;
    [OldName("FrontTextureScale")]
    public readonly Sync<float2> Tiling;
    [OldName("FrontTextureOffset")]
    public readonly Sync<float2> TilingOffset;
    [OldName("BehindTextureScale")]
    public readonly Sync<float2> HiddenTiling;
    [OldName("BehindTextureOffset")]
    public readonly Sync<float2> HiddenTilingOffset;
    [OldName("FrontTintColor")]
    public readonly Sync<colorHDR> BaseColor;
    [OldName("BehindTintColor")]
    public readonly Sync<colorHDR> HiddenColor;
    public readonly Sync<bool> UseVertexColor;
    public readonly Sync<BlendMode> BlendMode;
    public readonly Sync<Culling> Culling;
    [OldName("ZWrite")]
    public readonly Sync<ZWrite> DepthWrite;
    [OldName("ZTest")]
    public readonly Sync<ZTest> DepthTest;
    public readonly Sync<int> RenderQueue;

    // behind states texture under the behind transform, empty = behind reads BaseTexture
    [OldName("BehindTexture")]
    public readonly AssetRef<TextureAsset> HiddenTexture;
    // Cutout drops what falls under it, tested before the vertex colour
    public readonly Sync<float> AlphaCutoff;
    // both textures in polar UV around the UV square centre, angle on U, radius on V, each with its own scale and
    // offset
    // power bends the radius
    [OldName("PolarUVmapping")]
    public readonly Sync<bool> PolarUV;
    [OldName("PolarPower")]
    public readonly Sync<float> PolarExponent;
    // vertex colour interpolation, Linear or sRGB for gradients that step evenly
    [OldName("VertexColorInterpolationSpace")]
    public readonly Sync<ColorProfile> VertexColorSpace;
    // depth bias for the blended overlay's front/behind test, negative pulls toward the camera so less counts as
    // behind
    // the additive overlay splits by face and ignores it
    [OldName("OffsetFactor")]
    public readonly Sync<float> DepthOffsetSlope;
    [OldName("OffsetUnits")]
    public readonly Sync<float> DepthOffsetUnits;

    protected override MaterialType MaterialType => MaterialType.UnlitOverlay;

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

    public UnlitOverlayMaterial()
    {
        BaseTexture = new AssetRef<TextureAsset>(this);
        Tiling = new Sync<float2>(this, float2.One);
        TilingOffset = new Sync<float2>(this, float2.Zero);
        HiddenTiling = new Sync<float2>(this, float2.One);
        HiddenTilingOffset = new Sync<float2>(this, float2.Zero);
        BaseColor = new Sync<colorHDR>(this, colorHDR.White);
        HiddenColor = new Sync<colorHDR>(this, new colorHDR(0.5f, 0.5f, 0.5f, 0.5f));
        UseVertexColor = new Sync<bool>(this, true);
        BlendMode = new Sync<BlendMode>(this, Assets.BlendMode.Additive);
        Culling = new Sync<Culling>(this, Assets.Culling.None);
        DepthWrite = new Sync<ZWrite>(this, Assets.ZWrite.Off);
        DepthTest = new Sync<ZTest>(this, Assets.ZTest.Disabled);
        RenderQueue = new Sync<int>(this, 4010);

        HiddenTexture = new AssetRef<TextureAsset>(this);
        AlphaCutoff = new Sync<float>(this, 0.5f);
        PolarUV = new Sync<bool>(this, false);
        PolarExponent = new Sync<float>(this, 1f);
        VertexColorSpace = new Sync<ColorProfile>(this, ColorProfile.Linear);
        DepthOffsetSlope = new Sync<float>(this, 0f);
        DepthOffsetUnits = new Sync<float>(this, 0f);
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        asset.SetBlendMode(BlendMode.Value);
        asset.SetCulling(Culling.Value);
        asset.SetTexture("Texture", BaseTexture.Asset);
        asset.SetFloat2("FrontTextureScale", Tiling.Value);
        asset.SetFloat2("FrontTextureOffset", TilingOffset.Value);
        asset.SetFloat2("BehindTextureScale", HiddenTiling.Value);
        asset.SetFloat2("BehindTextureOffset", HiddenTilingOffset.Value);
        asset.SetColor("FrontTintColor", BaseColor.Value);
        asset.SetColor("BehindTintColor", HiddenColor.Value);
        asset.SetBool("UseVertexColor", UseVertexColor.Value);
        asset.SetInt("ZWrite", (int)DepthWrite.Value);
        asset.SetInt("ZTest", (int)DepthTest.Value);
        asset.SetInt("RenderQueue", RenderQueue.Value);
        asset.SetTexture("BehindTexture", HiddenTexture.Asset);
        asset.SetBool("UseBehindTexture", HiddenTexture.Asset != null);
        asset.SetFloat("AlphaCutoff", AlphaCutoff.Value);
        asset.SetBool("PolarMapping", PolarUV.Value);
        asset.SetFloat("PolarPower", PolarExponent.Value);
        asset.SetInt("VertexColorInterpolationSpace", (int)VertexColorSpace.Value);
        asset.SetFloat("OffsetFactor", DepthOffsetSlope.Value);
        asset.SetFloat("OffsetUnits", DepthOffsetUnits.Value);
    }
}
