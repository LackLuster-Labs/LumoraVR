// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

[ComponentCategory("Assets/Materials/UI")]
public class UICircleSegmentMaterial : MaterialProvider
{
    [OldName("FillTint")]
    public readonly Sync<colorHDR> FillColor;
    [OldName("OutlineTint")]
    public readonly Sync<colorHDR> EdgeColor;
    [OldName("Overlay")]
    public readonly Sync<bool> OnTop;
    [OldName("OverlayTint")]
    public readonly Sync<colorHDR> OnTopColor;

    [Group("Rendering")]
    public readonly Sync<BlendMode> BlendMode;
    public readonly Sync<Culling> Culling;
    [OldName("ZWrite")]
    public readonly Sync<ZWrite> DepthWrite;
    [OldName("ZTest")]
    public readonly Sync<ZTest> DepthTest;
    // depth bias, negative pulls toward the camera in depth only
    [OldName("OffsetFactor")]
    public readonly Sync<float> DepthOffsetSlope;
    [OldName("OffsetUnits")]
    public readonly Sync<float> DepthOffsetUnits;
    // -1 = default
    public readonly Sync<int> RenderQueue;

    [Group("Clip and stencil")]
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

    private const string ShippedFile = "res://Shaders/Mat_UICircleSegment.gdshader";
    private string? _stencil;
    private (BlendMode, ZWrite, ZTest, Culling, bool, bool, string?) _state;
    private bool _stateSet;
    private string? _source;

    public override bool UseLoadingPlaceholder => false;

    protected override MaterialType MaterialType => MaterialType.NamedShader;

    public UICircleSegmentMaterial()
    {
        FillColor = new Sync<colorHDR>(this, colorHDR.White);
        EdgeColor = new Sync<colorHDR>(this, colorHDR.White);
        OnTop = new Sync<bool>(this, false);
        OnTopColor = new Sync<colorHDR>(this, new colorHDR(1f, 1f, 1f, 0.73f));

        BlendMode = new Sync<BlendMode>(this, Assets.BlendMode.Alpha);
        Culling = new Sync<Culling>(this, Assets.Culling.Back);
        DepthWrite = new Sync<ZWrite>(this, Assets.ZWrite.Auto);
        DepthTest = new Sync<ZTest>(this, Assets.ZTest.LessOrEqual);
        DepthOffsetSlope = new Sync<float>(this, 0f);
        DepthOffsetUnits = new Sync<float>(this, 0f);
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

    public override bool TryGetPrimaryColor(out colorHDR color)
    {
        color = FillColor.Value;
        return true;
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        bool depthOffset = DepthOffsetSlope.Value != 0f || DepthOffsetUnits.Value != 0f;
        // overlay reads scene depth, only blended surfaces have it drawn behind them
        bool overlay = OnTop.Value && SpecialMaterialSource.IsBlended(BlendMode.Value);
        _stencil = SpecialMaterialSource.Stencil(StencilCompare.Value, StencilAction.Value, StencilReference.Value,
            StencilReadMask.Value, StencilWriteMask.Value);
        var state = (BlendMode.Value, DepthWrite.Value, DepthTest.Value, Culling.Value, depthOffset, overlay, _stencil);
        if (!_stateSet || state != _state)
        {
            _stateSet = true;
            _state = state;
            bool shipped = BlendMode.Value == Assets.BlendMode.Alpha && DepthWrite.Value == Assets.ZWrite.Auto
                && (DepthTest.Value is Assets.ZTest.LessOrEqual or Assets.ZTest.Less) && Culling.Value == Assets.Culling.Back
                && !depthOffset && !overlay && _stencil == null;
            _source = shipped ? null : SpecialMaterialSource.Unlit("UICircleSegment_Core", BlendMode.Value, DepthWrite.Value,
                DepthTest.Value, Culling.Value, depthOffset, _stencil, overlay ? "SEGMENT_OVERLAY" : null);
        }
        SpecialMaterialSource.Wear(asset, _source, ShippedFile);
        asset.SetBlendMode(BlendMode.Value);
        asset.SetCulling(Culling.Value);
        asset.SetFloat("RenderQueue", RenderQueue.Value);
        asset.SetFloat("OffsetFactor", DepthOffsetSlope.Value);
        asset.SetFloat("OffsetUnits", DepthOffsetUnits.Value);

        asset.SetColor("FillTint", FillColor.Value);
        asset.SetColor("OutlineTint", EdgeColor.Value);
        asset.SetColor("OverlayTint", OnTopColor.Value);

        var rect = ClipRect.Value;
        asset.SetBool("RectClip", UseClipRect.Value);
        asset.SetFloat4("Rect", new float4(rect.xMin, rect.yMin, rect.xMax, rect.yMax));
        asset.SetInt("ColorMask", (int)ColorWriteMask.Value);
    }
}
