// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

[ComponentCategory("Assets/Materials")]
public class ChannelMatrixMaterial : MaterialProvider
{
    // RED out
    public readonly Sync<float> RedFromRed;
    public readonly Sync<float> RedFromGreen;
    public readonly Sync<float> RedFromBlue;
    public readonly Sync<float> RedOffset;

    // GREEN out
    public readonly Sync<float> GreenFromRed;
    public readonly Sync<float> GreenFromGreen;
    public readonly Sync<float> GreenFromBlue;
    public readonly Sync<float> GreenOffset;

    // BLUE out
    public readonly Sync<float> BlueFromRed;
    public readonly Sync<float> BlueFromGreen;
    public readonly Sync<float> BlueFromBlue;
    public readonly Sync<float> BlueOffset;

    // applied after the matrix, per channel
    public readonly Sync<float> ClampRedMin;
    public readonly Sync<float> ClampGreenMin;
    public readonly Sync<float> ClampBlueMin;
    public readonly Sync<float> ClampRedMax;
    public readonly Sync<float> ClampGreenMax;
    public readonly Sync<float> ClampBlueMax;

    // glass tint and opacity over the filtered result
    public readonly Sync<colorHDR> Tint;

    // 5000 is past every ordinary transparent surface so filters draw after the world
    public readonly Sync<int> RenderQueue;

    // additive and multiply combine the filtered colour with the unfiltered one behind it
    // defaults = back faces culled, depth test off, so it shows through whats in front
    public readonly Sync<BlendMode> BlendMode;
    public readonly Sync<Culling> Culling;
    // Auto writes no depth. ZTest decides when it draws against what's already there
    public readonly Sync<ZWrite> ZWrite;
    public readonly Sync<ZTest> ZTest;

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

    protected override MaterialType MaterialType => MaterialType.ChannelMatrix;

    public ChannelMatrixMaterial()
    {
        // identity matrix so a fresh material is a clear pane, not black
        RedFromRed = new Sync<float>(this, 1f);
        RedFromGreen = new Sync<float>(this, 0f);
        RedFromBlue = new Sync<float>(this, 0f);
        RedOffset = new Sync<float>(this, 0f);

        GreenFromRed = new Sync<float>(this, 0f);
        GreenFromGreen = new Sync<float>(this, 1f);
        GreenFromBlue = new Sync<float>(this, 0f);
        GreenOffset = new Sync<float>(this, 0f);

        BlueFromRed = new Sync<float>(this, 0f);
        BlueFromGreen = new Sync<float>(this, 0f);
        BlueFromBlue = new Sync<float>(this, 1f);
        BlueOffset = new Sync<float>(this, 0f);

        ClampRedMin = new Sync<float>(this, 0f);
        ClampGreenMin = new Sync<float>(this, 0f);
        ClampBlueMin = new Sync<float>(this, 0f);
        ClampRedMax = new Sync<float>(this, 2f);
        ClampGreenMax = new Sync<float>(this, 2f);
        ClampBlueMax = new Sync<float>(this, 2f);

        Tint = new Sync<colorHDR>(this, colorHDR.White);
        RenderQueue = new Sync<int>(this, 5000);

        BlendMode = new Sync<BlendMode>(this, Assets.BlendMode.Opaque);
        Culling = new Sync<Culling>(this, Assets.Culling.Back);
        ZWrite = new Sync<ZWrite>(this, Assets.ZWrite.Auto);
        ZTest = new Sync<ZTest>(this, Assets.ZTest.Always);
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
        ScreenFilterShader.Apply(asset, "ChannelMatrix", new ScreenFilterState(BlendMode.Value, Culling.Value, ZWrite.Value,
            ZTest.Value, RenderQueue.Value, Rect.Value, RectClip.Value, ColorMask.Value, StencilComparison.Value,
            StencilOperation.Value, StencilID.Value, StencilWriteMask.Value, StencilReadMask.Value), 3500, opaqueWritesDepth: false);
        // packed per row, w = row offset, its the shaders layout
        asset.SetColor("LevelsR", new colorHDR(RedFromRed.Value, RedFromGreen.Value, RedFromBlue.Value, RedOffset.Value));
        asset.SetColor("LevelsG", new colorHDR(GreenFromRed.Value, GreenFromGreen.Value, GreenFromBlue.Value, GreenOffset.Value));
        asset.SetColor("LevelsB", new colorHDR(BlueFromRed.Value, BlueFromGreen.Value, BlueFromBlue.Value, BlueOffset.Value));

        asset.SetFloat3("ClampMin", new float3(ClampRedMin.Value, ClampGreenMin.Value, ClampBlueMin.Value));
        asset.SetFloat3("ClampMax", new float3(ClampRedMax.Value, ClampGreenMax.Value, ClampBlueMax.Value));

        asset.SetColor("Tint", Tint.Value);
    }
}
