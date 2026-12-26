// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

// draws before the transparent band and writes depth when opaque with DepthWrite Auto, or transparent surfaces behind it
// draw unpixelated over it
// Resolution counts the whole screen not the surface -xlinka
[ComponentCategory("Assets/Materials/Screen Filters")]
public class ScreenPixelateMaterial : MaterialProvider
{
    public readonly Sync<float2> Resolution;
    [OldName("ResolutionMagnitudeTexture")]
    public readonly AssetRef<TextureAsset> ResolutionTexture;
    [OldName("ResolutionTextureScale")]
    public readonly Sync<float2> ResolutionTiling;
    [OldName("ResolutionTextureOffset")]
    public readonly Sync<float2> ResolutionTilingOffset;

    // additive/multiply mix the filtered colour with the unfiltered one behind it
    [Group("Rendering")]
    public readonly Sync<BlendMode> BlendMode;
    public readonly Sync<Culling> Culling;
    // Auto writes depth when opaque or cutout
    [OldName("ZWrite")]
    public readonly Sync<ZWrite> DepthWrite;
    [OldName("ZTest")]
    public readonly Sync<ZTest> DepthTest;
    // -1 = queue 2900, just before normal transparents
    public readonly Sync<int> RenderQueue;

    // UI use, clip rect in the meshs local xy, written channels, stencil test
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

    public ScreenPixelateMaterial()
    {
        Resolution = new Sync<float2>(this, new float2(100f, 100f));
        ResolutionTexture = new AssetRef<TextureAsset>(this);
        ResolutionTiling = new Sync<float2>(this, float2.One);
        ResolutionTilingOffset = new Sync<float2>(this, float2.Zero);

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
        ScreenFilterShader.Apply(asset, "Pixelate", new ScreenFilterState(BlendMode.Value, Culling.Value, DepthWrite.Value,
            DepthTest.Value, RenderQueue.Value, ClipRect.Value, UseClipRect.Value, ColorWriteMask.Value, StencilCompare.Value,
            StencilAction.Value, StencilReference.Value, StencilWriteMask.Value, StencilReadMask.Value), 2900, opaqueWritesDepth: true);
        asset.SetFloat2("Resolution", Resolution.Value);
        asset.SetTexture("ResolutionTexture", ResolutionTexture.Asset);
        var scale = ResolutionTiling.Value;
        var offset = ResolutionTilingOffset.Value;
        asset.SetFloat4("ResolutionTextureTransform", new float4(scale.x, scale.y, offset.x, offset.y));
    }
}
