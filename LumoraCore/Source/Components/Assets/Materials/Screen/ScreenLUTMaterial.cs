// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

// table is a 2D strip, N slices of N by N like 256 by 16 or 1024 by 32, red across, green down, blue picks the slice
// LookupInSRGB looks up gamma encoded, off and the table is linear in linear out -xlinka
[ComponentCategory("Assets/Materials/Screen Filters")]
public class ScreenLUTMaterial : MaterialProvider
{
    [OldName("LUT")]
    public readonly AssetRef<TextureAsset> Table;
    [OldName("SecondaryLUT")]
    public readonly AssetRef<TextureAsset> SecondTable;
    [OldName("UseSRGB")]
    public readonly Sync<bool> LookupInSRGB;

    [Range(0f, 1f, "0.00")]
    [OldName("Lerp")]
    public readonly Sync<float> Crossfade;

    // additive and multiply combine the graded colour with the ungraded one behind it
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

    protected override MaterialType MaterialType => MaterialType.LUT;

    public override bool UseLoadingPlaceholder => false;

    public ScreenLUTMaterial()
    {
        Table = new AssetRef<TextureAsset>(this);
        SecondTable = new AssetRef<TextureAsset>(this);
        LookupInSRGB = new Sync<bool>(this, true);
        Crossfade = new Sync<float>(this, 0f);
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
        ScreenFilterShader.Apply(asset, "LUT", new ScreenFilterState(BlendMode.Value, Culling.Value, DepthWrite.Value,
            DepthTest.Value, RenderQueue.Value, ClipRect.Value, UseClipRect.Value, ColorWriteMask.Value, StencilCompare.Value,
            StencilAction.Value, StencilReference.Value, StencilWriteMask.Value, StencilReadMask.Value), 3500, opaqueWritesDepth: false);
        asset.SetTexture("LutTexture", Table.Asset);
        asset.SetTexture("SecondaryLutTexture", SecondTable.Asset);
        asset.SetBool("UseSrgb", LookupInSRGB.Value);
        asset.SetFloat("LutLerp", Crossfade.Value);
    }
}
