// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

[ComponentCategory("Assets/Materials/Screen Filters")]
public class ScreenGrayscaleMaterial : MaterialProvider
{
    [Range(0f, 1f, "0.00")]
    [OldName("RatioRed")]
    public readonly Sync<float> RedWeight;
    [Range(0f, 1f, "0.00")]
    [OldName("RatioGreen")]
    public readonly Sync<float> GreenWeight;
    [Range(0f, 1f, "0.00")]
    [OldName("RatioBlue")]
    public readonly Sync<float> BlueWeight;
    [Range(0f, 1f, "0.00")]
    [OldName("Lerp")]
    public readonly Sync<float> Amount;
    [OldName("Gradient")]
    public readonly AssetRef<TextureAsset> GradientTexture;

    // additive and multiply combine the filtered colour with the unfiltered one behind it
    [Group("Rendering")]
    public readonly Sync<BlendMode> BlendMode;
    public readonly Sync<Culling> Culling;
    // Auto writes no depth
    [OldName("ZWrite")]
    public readonly Sync<ZWrite> DepthWrite;
    [OldName("ZTest")]
    public readonly Sync<ZTest> DepthTest;
    // -1 draws at 3500, after ordinary transparent surfaces
    public readonly Sync<int> RenderQueue;

    // for UI use, clip rect in the meshs own x/y, channels written, stencil test
    [Group("Canvas")]
    [OldName("Rect")]
    public readonly Sync<Rect> ClipRect;
    [OldName("RectClip")]
    public readonly Sync<bool> UseClipRect;
    [OldName("ColorMask")]
    public readonly Sync<ColorMask> ColorWriteMask;
    [OldName("StencilComparison")]
    public readonly Sync<StencilComparison> StencilCompare;
    [OldName("StencilOperation")]
    public readonly Sync<StencilOperation> StencilAction;
    [OldName("StencilID")]
    public readonly Sync<byte> StencilReference;
    public readonly Sync<byte> StencilWriteMask;
    public readonly Sync<byte> StencilReadMask;

    protected override MaterialType MaterialType => MaterialType.NamedShader;

    public override bool UseLoadingPlaceholder => false;

    public ScreenGrayscaleMaterial()
    {
        RedWeight = new Sync<float>(this, 0.3f);
        GreenWeight = new Sync<float>(this, 0.59f);
        BlueWeight = new Sync<float>(this, 0.11f);
        Amount = new Sync<float>(this, 1f);
        GradientTexture = new AssetRef<TextureAsset>(this);

        BlendMode = new Sync<BlendMode>(this, Assets.BlendMode.Opaque);
        Culling = new Sync<Culling>(this, Assets.Culling.Back);
        DepthWrite = new Sync<ZWrite>(this, Assets.ZWrite.Auto);
        DepthTest = new Sync<ZTest>(this, Assets.ZTest.LessOrEqual);
        RenderQueue = new Sync<int>(this, -1);

        ClipRect = new Sync<Rect>(this, Lumora.Core.Math.Rect.Zero);
        UseClipRect = new Sync<bool>(this, false);
        ColorWriteMask = new Sync<ColorMask>(this, Assets.ColorMask.RGBA);
        StencilCompare = new Sync<StencilComparison>(this, Assets.StencilComparison.Always);
        StencilAction = new Sync<StencilOperation>(this, Assets.StencilOperation.Keep);
        StencilReference = new Sync<byte>(this, 0);
        StencilWriteMask = new Sync<byte>(this, byte.MaxValue);
        StencilReadMask = new Sync<byte>(this, byte.MaxValue);
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        ScreenFilterShader.Apply(asset, "Grayscale", new ScreenFilterState(BlendMode.Value, Culling.Value, DepthWrite.Value,
            DepthTest.Value, RenderQueue.Value, ClipRect.Value, UseClipRect.Value, ColorWriteMask.Value, StencilCompare.Value,
            StencilAction.Value, StencilReference.Value, StencilWriteMask.Value, StencilReadMask.Value), 3500, opaqueWritesDepth: false);
        asset.SetFloat3("GrayscaleRatios", new float3(RedWeight.Value, GreenWeight.Value, BlueWeight.Value));
        asset.SetFloat("LerpAmount", Amount.Value);
        asset.SetTexture("GradientTexture", GradientTexture.Asset);
    }
}
