// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Assets;

[ComponentCategory("Assets/Materials")]
public class DepthMaterial : MaterialProvider
{
    public readonly Sync<float> Multiply;
    public readonly Sync<float> Offset;
    public readonly Sync<bool> Clip;
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> ClipStart;
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> ClipEnd;

    // additive and multiply combine the grey with the colour behind it
    [Group("Rendering")]
    public readonly Sync<BlendMode> BlendMode;
    public readonly Sync<Culling> Culling;
    // Auto writes no depth
    public readonly Sync<ZWrite> ZWrite;
    public readonly Sync<ZTest> ZTest;
    // -1 draws at 3500, after ordinary transparent surfaces
    public readonly Sync<int> RenderQueue;

    // for UI use, clip rect in the meshs own x/y, channels written, stencil test
    [Group("Canvas")]
    public readonly Sync<Rect> Rect;
    public readonly Sync<bool> RectClip;
    public readonly Sync<ColorMask> ColorMask;
    public readonly Sync<StencilComparison> StencilComparison;
    public readonly Sync<StencilOperation> StencilOperation;
    public readonly Sync<byte> StencilID;
    public readonly Sync<byte> StencilWriteMask;
    public readonly Sync<byte> StencilReadMask;

    protected override MaterialType MaterialType => MaterialType.NamedShader;

    public override bool UseLoadingPlaceholder => false;

    public DepthMaterial()
    {
        Multiply = new Sync<float>(this, 1f);
        Offset = new Sync<float>(this, 0f);
        Clip = new Sync<bool>(this, false);
        ClipStart = new Sync<float>(this, 0f);
        ClipEnd = new Sync<float>(this, 10f);

        BlendMode = new Sync<BlendMode>(this, Assets.BlendMode.Opaque);
        Culling = new Sync<Culling>(this, Assets.Culling.Back);
        ZWrite = new Sync<ZWrite>(this, Assets.ZWrite.Auto);
        ZTest = new Sync<ZTest>(this, Assets.ZTest.LessOrEqual);
        RenderQueue = new Sync<int>(this, -1);

        Rect = new Sync<Rect>(this, Lumora.Core.Math.Rect.Zero);
        RectClip = new Sync<bool>(this, false);
        ColorMask = new Sync<ColorMask>(this, Assets.ColorMask.RGBA);
        StencilComparison = new Sync<StencilComparison>(this, Assets.StencilComparison.Always);
        StencilOperation = new Sync<StencilOperation>(this, Assets.StencilOperation.Keep);
        StencilID = new Sync<byte>(this, 0);
        StencilWriteMask = new Sync<byte>(this, byte.MaxValue);
        StencilReadMask = new Sync<byte>(this, byte.MaxValue);
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        ScreenFilterShader.Apply(asset, "Depth", new ScreenFilterState(BlendMode.Value, Culling.Value, ZWrite.Value,
            ZTest.Value, RenderQueue.Value, Rect.Value, RectClip.Value, ColorMask.Value, StencilComparison.Value,
            StencilOperation.Value, StencilID.Value, StencilWriteMask.Value, StencilReadMask.Value), 3500, opaqueWritesDepth: false);
        asset.SetFloat("DepthMultiply", Multiply.Value);
        asset.SetFloat("DepthOffset", Offset.Value);
        asset.SetBool("UseClipRange", Clip.Value);
        asset.SetFloat("ClipStart", ClipStart.Value);
        asset.SetFloat("ClipEnd", ClipEnd.Value);
    }
}
