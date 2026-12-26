// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

[ComponentCategory("Assets/Materials/Screen Filters")]
public class ScreenColorMatrixMaterial : MaterialProvider
{
    [OldName("RedFromRed")]
    public readonly Sync<float> RedR;
    [OldName("RedFromGreen")]
    public readonly Sync<float> RedG;
    [OldName("RedFromBlue")]
    public readonly Sync<float> RedB;
    [OldName("RedOffset")]
    public readonly Sync<float> RedAdd;

    [OldName("GreenFromRed")]
    public readonly Sync<float> GreenR;
    [OldName("GreenFromGreen")]
    public readonly Sync<float> GreenG;
    [OldName("GreenFromBlue")]
    public readonly Sync<float> GreenB;
    [OldName("GreenOffset")]
    public readonly Sync<float> GreenAdd;

    [OldName("BlueFromRed")]
    public readonly Sync<float> BlueR;
    [OldName("BlueFromGreen")]
    public readonly Sync<float> BlueG;
    [OldName("BlueFromBlue")]
    public readonly Sync<float> BlueB;
    [OldName("BlueOffset")]
    public readonly Sync<float> BlueAdd;

    // applied after the matrix, per channel
    [OldName("ClampRedMin")]
    public readonly Sync<float> RedMin;
    [OldName("ClampGreenMin")]
    public readonly Sync<float> GreenMin;
    [OldName("ClampBlueMin")]
    public readonly Sync<float> BlueMin;
    [OldName("ClampRedMax")]
    public readonly Sync<float> RedMax;
    [OldName("ClampGreenMax")]
    public readonly Sync<float> GreenMax;
    [OldName("ClampBlueMax")]
    public readonly Sync<float> BlueMax;

    // glass tint and opacity over the filtered result
    public readonly Sync<colorHDR> Tint;

    // 5000 is past every ordinary transparent surface so filters draw after the world
    public readonly Sync<int> RenderQueue;

    // additive and multiply combine the filtered colour with the unfiltered one behind it
    // defaults = back faces culled, depth test off, so it shows through whats in front
    public readonly Sync<BlendMode> BlendMode;
    public readonly Sync<Culling> Culling;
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

    protected override MaterialType MaterialType => MaterialType.ColorMatrix;

    public ScreenColorMatrixMaterial()
    {
        // identity matrix so a fresh material is a clear pane, not black
        RedR = new Sync<float>(this, 1f);
        RedG = new Sync<float>(this, 0f);
        RedB = new Sync<float>(this, 0f);
        RedAdd = new Sync<float>(this, 0f);

        GreenR = new Sync<float>(this, 0f);
        GreenG = new Sync<float>(this, 1f);
        GreenB = new Sync<float>(this, 0f);
        GreenAdd = new Sync<float>(this, 0f);

        BlueR = new Sync<float>(this, 0f);
        BlueG = new Sync<float>(this, 0f);
        BlueB = new Sync<float>(this, 1f);
        BlueAdd = new Sync<float>(this, 0f);

        RedMin = new Sync<float>(this, 0f);
        GreenMin = new Sync<float>(this, 0f);
        BlueMin = new Sync<float>(this, 0f);
        RedMax = new Sync<float>(this, 2f);
        GreenMax = new Sync<float>(this, 2f);
        BlueMax = new Sync<float>(this, 2f);

        Tint = new Sync<colorHDR>(this, colorHDR.White);
        RenderQueue = new Sync<int>(this, 5000);

        BlendMode = new Sync<BlendMode>(this, Assets.BlendMode.Opaque);
        Culling = new Sync<Culling>(this, Assets.Culling.Back);
        DepthWrite = new Sync<ZWrite>(this, Assets.ZWrite.Auto);
        DepthTest = new Sync<ZTest>(this, Assets.ZTest.Always);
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
        ScreenFilterShader.Apply(asset, "ChannelMatrix", new ScreenFilterState(BlendMode.Value, Culling.Value, DepthWrite.Value,
            DepthTest.Value, RenderQueue.Value, ClipRect.Value, UseClipRect.Value, ColorWriteMask.Value, StencilCompare.Value,
            StencilAction.Value, StencilReference.Value, StencilWriteMask.Value, StencilReadMask.Value), 3500, opaqueWritesDepth: false);
        // packed per row, w = row offset, its the shaders layout
        asset.SetColor("LevelsR", new colorHDR(RedR.Value, RedG.Value, RedB.Value, RedAdd.Value));
        asset.SetColor("LevelsG", new colorHDR(GreenR.Value, GreenG.Value, GreenB.Value, GreenAdd.Value));
        asset.SetColor("LevelsB", new colorHDR(BlueR.Value, BlueG.Value, BlueB.Value, BlueAdd.Value));

        asset.SetFloat3("ClampMin", new float3(RedMin.Value, GreenMin.Value, BlueMin.Value));
        asset.SetFloat3("ClampMax", new float3(RedMax.Value, GreenMax.Value, BlueMax.Value));

        asset.SetColor("Tint", Tint.Value);
    }
}
