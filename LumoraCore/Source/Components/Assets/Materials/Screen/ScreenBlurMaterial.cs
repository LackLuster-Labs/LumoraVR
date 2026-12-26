// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Assets;

[ComponentCategory("Assets/Materials/Screen Filters")]
public class ScreenBlurMaterial : MaterialProvider
{
    public readonly Sync<BlurMode> Mode;
    // pixels, per-tap spread for Gaussian, block size for Pixelate
    public readonly Sync<float> Radius;
    // alpha = how far the blur mixes toward the colour
    [OldName("TintColor")]
    public readonly Sync<colorHDR> Tint;
    public readonly Sync<float> Opacity;
    public readonly Sync<BlendMode> BlendMode;
    public readonly Sync<Culling> Culling;
    public readonly Sync<int> RenderQueue;
    [OldName("Rect")]
    public readonly Sync<Rect> ClipRect;
    [OldName("RectClip")]
    public readonly Sync<bool> UseClipRect;

    // Spread = fraction of the screen per axis, DepthFade = metres
    public readonly Sync<int> Iterations;
    public readonly Sync<float2> Spread;
    [OldName("SpreadMagnitudeTexture")]
    public readonly AssetRef<TextureAsset> SpreadTexture;
    [OldName("SpreadTextureScale")]
    public readonly Sync<float2> SpreadTiling;
    [OldName("SpreadTextureOffset")]
    public readonly Sync<float2> SpreadTilingOffset;
    [OldName("UsePoissonDisc")]
    public readonly Sync<bool> PoissonSampling;
    [Quantity(typeof(DistanceKind))]
    [OldName("DepthFadeDivisor")]
    public readonly Sync<float> DepthFade;
    // bends the scatter's reads by the surface normal, more for nearer surfaces
    [OldName("Refract")]
    public readonly Sync<bool> UseRefraction;
    [OldName("RefractionStrength")]
    public readonly Sync<float> RefractStrength;
    [OldName("NormalMap")]
    public readonly AssetRef<TextureAsset> NormalTexture;
    [OldName("NormalTextureScale")]
    public readonly Sync<float2> NormalTiling;
    [OldName("NormalTextureOffset")]
    public readonly Sync<float2> NormalTilingOffset;

    // defaults are the backdrops, depth ignored, colour only, no stencil
    // Auto writes depth for opaque or cutout, none for blended
    [OldName("ZWrite")]
    public readonly Sync<ZWrite> DepthWrite;
    [OldName("ZTest")]
    public readonly Sync<ZTest> DepthTest;
    [OldName("StencilComparison")]
    public readonly Sync<StencilComparison> StencilCompare;
    [OldName("StencilOperation")]
    public readonly Sync<StencilOperation> StencilAction;
    [OldName("StencilID")]
    public readonly Sync<byte> StencilReference;
    public readonly Sync<byte> StencilWriteMask;
    public readonly Sync<byte> StencilReadMask;

    // last update swapped the shipped file for a generated shader
    private bool _generatedVariant;

    protected override MaterialType MaterialType => MaterialType.ScreenBlur;

    public ScreenBlurMaterial()
    {
        Mode = new Sync<BlurMode>(this, BlurMode.Gaussian);
        Radius = new Sync<float>(this, 6f);
        Tint = new Sync<colorHDR>(this, new colorHDR(0.03f, 0.03f, 0.06f, 0.55f));
        Opacity = new Sync<float>(this, 0.85f);
        BlendMode = new Sync<BlendMode>(this, Assets.BlendMode.Alpha);
        Culling = new Sync<Culling>(this, Assets.Culling.None);
        RenderQueue = new Sync<int>(this, 4050);
        ClipRect = new Sync<Rect>(this, default);
        UseClipRect = new Sync<bool>(this, false);

        Iterations = new Sync<int>(this, 10);
        Spread = new Sync<float2>(this, new float2(0.005f, 0.005f));
        SpreadTexture = new AssetRef<TextureAsset>(this);
        SpreadTiling = new Sync<float2>(this, float2.One);
        SpreadTilingOffset = new Sync<float2>(this, float2.Zero);
        PoissonSampling = new Sync<bool>(this, true);
        DepthFade = new Sync<float>(this, 0.1f);
        UseRefraction = new Sync<bool>(this, false);
        RefractStrength = new Sync<float>(this, 0.05f);
        NormalTexture = new AssetRef<TextureAsset>(this);
        NormalTiling = new Sync<float2>(this, float2.One);
        NormalTilingOffset = new Sync<float2>(this, float2.Zero);
        DepthWrite = new Sync<ZWrite>(this, Assets.ZWrite.Off);
        DepthTest = new Sync<ZTest>(this, Assets.ZTest.Always);
        StencilCompare = new Sync<StencilComparison>(this, Assets.StencilComparison.Always);
        StencilAction = new Sync<StencilOperation>(this, Assets.StencilOperation.Keep);
        StencilReference = new Sync<byte>(this, 0);
        StencilWriteMask = new Sync<byte>(this, byte.MaxValue);
        StencilReadMask = new Sync<byte>(this, byte.MaxValue);
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        var rect = ClipRect.Value;
        asset.SetBlendMode(BlendMode.Value);
        asset.SetCulling(Culling.Value);
        _generatedVariant = MaterialVariantSource.Apply(asset, VariantSource(), ShippedFile, _generatedVariant);
        asset.SetInt("BlurMode", (int)Mode.Value);
        asset.SetFloat("BlurRadius", Radius.Value);
        asset.SetColor("TintColor", Tint.Value);
        asset.SetFloat("Opacity", Opacity.Value);
        asset.SetFloat4("Rect", new float4(rect.xMin, rect.yMin, rect.xMax, rect.yMax));
        asset.SetBool("RectClip", UseClipRect.Value);
        asset.SetInt("RenderQueue", RenderQueue.Value);

        asset.SetInt("Iterations", Iterations.Value);
        asset.SetFloat2("Spread", Spread.Value);
        asset.SetTexture("SpreadMagnitudeTexture", SpreadTexture.Asset);
        asset.SetBool("UseSpreadMagnitudeTexture", SpreadTexture.Asset != null);
        asset.SetFloat2("SpreadTextureScale", SpreadTiling.Value);
        asset.SetFloat2("SpreadTextureOffset", SpreadTilingOffset.Value);
        asset.SetBool("UsePoissonDisc", PoissonSampling.Value);
        asset.SetFloat("DepthFadeDivisor", DepthFade.Value);
        asset.SetBool("UseRefraction", UseRefraction.Value);
        asset.SetFloat("RefractionStrength", RefractStrength.Value);
        asset.SetTexture("NormalMap", NormalTexture.Asset);
        asset.SetBool("UseNormalMap", NormalTexture.Asset != null);
        asset.SetFloat2("NormalTextureScale", NormalTiling.Value);
        asset.SetFloat2("NormalTextureOffset", NormalTilingOffset.Value);
    }

    private const string ShippedFile = "res://Shaders/Blur.gdshader";

    // null in the backdrop state, opaque, cutout and alpha all mix since the blur carries its own opacity, 1 when opaque
    private string? VariantSource()
    {
        var blend = BlendMode.Value;
        bool writesDepth = DepthWrite.Value switch
        {
            Assets.ZWrite.On => true,
            Assets.ZWrite.Off => false,
            _ => !RenderModeText.IsBlended(blend),
        };
        var test = DepthTest.Value;
        string depthTest = RenderModeText.DepthTest(test);
        string stencil = RenderModeText.Stencil(StencilCompare.Value, StencilAction.Value, StencilReference.Value,
            StencilWriteMask.Value, StencilReadMask.Value);
        bool never = test == Assets.ZTest.Never || StencilCompare.Value == Assets.StencilComparison.Never;
        bool scatter = Mode.Value == BlurMode.Scatter;
        bool mixes = blend is not (Assets.BlendMode.Additive or Assets.BlendMode.Multiply or Assets.BlendMode.Transparent);
        if (mixes && !writesDepth && depthTest == "depth_test_disabled" && Culling.Value == Assets.Culling.None
            && stencil.Length == 0 && !never && !scatter)
            return null;

        var sb = new System.Text.StringBuilder("shader_type spatial;\nrender_mode unshaded, ");
        sb.Append(RenderModeText.Blend(blend)).Append(writesDepth ? ", depth_draw_always" : ", depth_draw_never");
        if (depthTest.Length > 0)
            sb.Append(", ").Append(depthTest);
        sb.Append(", ").Append(RenderModeText.Cull(Culling.Value)).Append(";\n");
        sb.Append(stencil);
        if (scatter)
            sb.Append("#define BLUR_SCATTER\n");
        if (never)
            sb.Append("#define BLUR_NEVER\n");
        sb.Append("#include \"res://Shaders/Blur_Core.gdshaderinc\"\n");
        return sb.ToString();
    }
}
