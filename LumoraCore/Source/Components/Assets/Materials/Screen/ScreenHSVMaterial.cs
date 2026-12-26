// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

[ComponentCategory("Assets/Materials/Screen Filters")]
public class ScreenHSVMaterial : MaterialProvider
{
    [OldName("HSV_Offset")]
    public readonly Sync<float3> HSVShift;
    [OldName("HSV_Multiply")]
    public readonly Sync<float3> HSVScale;

    // additive and multiply combine the shifted colour with the unshifted one behind it
    public readonly Sync<BlendMode> BlendMode;
    public readonly Sync<Culling> Culling;

    // -1 draws at 3500, after ordinary transparent surfaces
    public readonly Sync<int> RenderQueue;

    // Auto writes no depth
    [OldName("ZWrite")]
    public readonly Sync<ZWrite> DepthWrite;
    [OldName("ZTest")]
    public readonly Sync<ZTest> DepthTest;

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

    protected override MaterialType MaterialType => MaterialType.HSV;

    public override bool UseLoadingPlaceholder => false;

    public ScreenHSVMaterial()
    {
        HSVShift = new Sync<float3>(this, new float3(0.2f, 0.2f, 0.2f));
        HSVScale = new Sync<float3>(this, new float3(1f, 1f, 1f));
        BlendMode = new Sync<BlendMode>(this, Assets.BlendMode.Opaque);
        Culling = new Sync<Culling>(this, Assets.Culling.Back);
        RenderQueue = new Sync<int>(this, -1);

        DepthWrite = new Sync<ZWrite>(this, Assets.ZWrite.Auto);
        DepthTest = new Sync<ZTest>(this, Assets.ZTest.LessOrEqual);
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
        ScreenFilterShader.Apply(asset, "HSV", new ScreenFilterState(BlendMode.Value, Culling.Value, DepthWrite.Value,
            DepthTest.Value, RenderQueue.Value, ClipRect.Value, UseClipRect.Value, ColorWriteMask.Value, StencilCompare.Value,
            StencilAction.Value, StencilReference.Value, StencilWriteMask.Value, StencilReadMask.Value), 3500, opaqueWritesDepth: false);
        asset.SetFloat3("HsvOffset", HSVShift.Value);
        asset.SetFloat3("HsvMultiply", HSVScale.Value);
    }
}
