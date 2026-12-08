// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Assets;

// same clipping conventions as UIUnlitMaterial, shader is res://Shaders/UI_ColorGradient.gdshader
[ComponentCategory("Assets/Materials/UI")]
public class ColorGradientMaterial : MaterialProvider
{
    public readonly Sync<ColorGradientMode> Mode;
    // degrees [0,360) for the SaturationValue square
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> Hue;
    // false = horizontal, true = vertical
    public readonly Sync<bool> Vertical;
    // TwoColor start, and the ramped color for AlphaRamp
    public readonly Sync<colorHDR> ColorA;
    public readonly Sync<colorHDR> ColorB;
    // canvas pixels, used by AlphaRamp
    public readonly Sync<float> CheckerPx;

    public readonly Sync<BlendMode> BlendMode;
    // hidden, canvas winding picks the side same as canvas text so nothing reads this
    [HideInInspector]
    public readonly Sync<Culling> Culling;
    public readonly Sync<int> RenderQueue;
    [OldName("Rect")]
    public readonly Sync<Rect> ClipRect;
    [OldName("RectClip")]
    public readonly Sync<bool> UseClipRect;
    public readonly Sync<float2> ClipOffset;
    [OldName("ColorMask")]
    public readonly Sync<ColorMask> ColorWriteMask;

    protected override MaterialType MaterialType => MaterialType.UIColorGradient;

    public ColorGradientMaterial()
    {
        Mode = new Sync<ColorGradientMode>(this, ColorGradientMode.SaturationValue);
        Hue = new Sync<float>(this, 0f);
        Vertical = new Sync<bool>(this, false);
        ColorA = new Sync<colorHDR>(this, new colorHDR(0f, 0f, 0f, 1f));
        ColorB = new Sync<colorHDR>(this, colorHDR.White);
        CheckerPx = new Sync<float>(this, 8f);
        BlendMode = new Sync<BlendMode>(this, Assets.BlendMode.Alpha);
        Culling = new Sync<Culling>(this, Assets.Culling.None);
        RenderQueue = new Sync<int>(this, -1);
        ClipRect = new Sync<Rect>(this, Lumora.Core.Math.Rect.Zero);
        UseClipRect = new Sync<bool>(this, false);
        ClipOffset = new Sync<float2>(this, float2.Zero);
        ColorWriteMask = new Sync<ColorMask>(this, Assets.ColorMask.RGBA);
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        var rect = ClipRect.Value;

        asset.SetBlendMode(BlendMode.Value);
        asset.SetCulling(Culling.Value);
        // explicit property keys, not field names, so snake_case mapping hits the exact uniforms
        // GradientMode -> gradient_mode, CheckerPx -> checker_px, ColorA -> color_a -xlinka
        asset.SetInt("GradientMode", (int)Mode.Value);
        asset.SetFloat("Hue", Hue.Value);
        asset.SetBool("Vertical", Vertical.Value);
        asset.SetColor("ColorA", ColorA.Value);
        asset.SetColor("ColorB", ColorB.Value);
        asset.SetFloat("CheckerPx", CheckerPx.Value);
        asset.SetInt("RenderQueue", RenderQueue.Value);
        asset.SetFloat4("Rect", new float4(rect.xMin, rect.yMin, rect.xMax, rect.yMax));
        asset.SetBool("RectClip", UseClipRect.Value);
        asset.SetFloat2("ClipOffset", ClipOffset.Value);
        asset.SetInt("ColorMask", (int)ColorWriteMask.Value);
    }

    public override bool TryGetPrimaryColor(out colorHDR color)
    {
        if (Mode.Value is ColorGradientMode.TwoColor or ColorGradientMode.AlphaRamp)
        {
            color = ColorA.Value;
            return true;
        }
        color = colorHDR.White;
        return false;
    }
}
