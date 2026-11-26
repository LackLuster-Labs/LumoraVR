// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Text;
using Lumora.Core.Math;

namespace Lumora.Core.Assets;

// Shares UITextMaterial glyphs, with depth testing and writing: letters occlude later world UI, and nearer geometry hides them.
[ComponentCategory("Assets/Materials")]
public class TextMaterial : MaterialProvider, ICommonMaterial
{
    public readonly AssetRef<TextureAsset> Texture;
    public readonly Sync<float2> TextureScale;
    public readonly Sync<float2> TextureOffset;
    public readonly Sync<colorHDR> TintColor;
    public readonly Sync<bool> UseVertexColor;
    public readonly Sync<float> PixelRange;
    // atlas is a distance field in RGB not coverage in alpha. TextRenderer sets it per atlas from atlas.IsMSDF, false
    // = plain coverage path -xlinka
    public readonly Sync<bool> UseMSDF;

    // thickness in atlas texels, 0 = no outline. maps to outline_color / outline_thickness
    // face draws over the ring, so a near-zero alpha face leaves the glyph hollow
    public readonly Sync<colorHDR> OutlineColor;
    public readonly Sync<float> OutlineThickness;
    // atlas texels, dilate pushes the face edge out and negative thins, softness adds edge blur. distance-field atlases only
    public readonly Sync<float> FaceDilate;
    public readonly Sync<float> FaceSoftness;
    // sweeping highlight across the letters, 0 = off
    public readonly Sync<float> Shimmer;
    public readonly Sync<colorHDR> ShimmerColor;
    public readonly Sync<bool> AlphaClip;
    public readonly Sync<float> AlphaCutoff;
    public readonly Sync<BlendMode> BlendMode;
    public readonly Sync<Culling> Culling;
    public readonly Sync<ZWrite> ZWrite;
    public readonly Sync<ZTest> ZTest;
    public readonly Sync<int> RenderQueue;
    // culling is relative to the reading side, Back hides the rear, None is the default and draws both
    // a colour mask without RGB draws nothing but still writes stencil, thats how text cuts its letters out of
    // something drawn after it
    public readonly Sync<ColorMask> ColorMask;
    public readonly Sync<StencilComparison> StencilComparison;
    public readonly Sync<StencilOperation> StencilOperation;
    public readonly Sync<byte> StencilID;
    public readonly Sync<byte> StencilWriteMask;
    public readonly Sync<byte> StencilReadMask;
    // depth bias, Factor scales the depth slope, Units the smallest depth step. negative pulls toward the camera so
    // text on a surface wins
    public readonly Sync<float> OffsetFactor;
    public readonly Sync<float> OffsetUnits;
    // fill of the glyph quad outside the letter. auto = face colour, or outline colour if any, at zero alpha so edges
    // fade without a fringe
    // otherwise BackgroundColor, with alpha it draws a box behind every letter. distance-field atlases only
    public readonly Sync<bool> AutoBackgroundColor;
    public readonly Sync<colorHDR> BackgroundColor;

    private bool _variantOn;

    // fires on any change, text using this as TextRenderer.Style copies it again
    public event Action<TextMaterial>? LookChanged;

    // same DirectTexture override as UITextMaterial, transient atlas with no provider component, bound without an
    // AssetRef -xlinka
    public TextureAsset DirectTexture { get; set; } = null!;

    public override bool UseLoadingPlaceholder => false;

    protected override MaterialType MaterialType => MaterialType.Text;

    public colorHDR Color
    {
        get => TintColor.Value;
        set => TintColor.Value = value;
    }

    public IAssetProvider<TextureAsset> MainTexture
    {
        get => Texture.Target;
        set => Texture.Target = value;
    }

    public TextMaterial()
    {
        Texture = new AssetRef<TextureAsset>(this);
        TextureScale = new Sync<float2>(this, float2.One);
        TextureOffset = new Sync<float2>(this, float2.Zero);
        TintColor = new Sync<colorHDR>(this, colorHDR.White);
        UseVertexColor = new Sync<bool>(this, true);
        PixelRange = new Sync<float>(this, 8f);
        UseMSDF = new Sync<bool>(this, false);
        OutlineColor = new Sync<colorHDR>(this, new colorHDR(0f, 0f, 0f, 0f));
        OutlineThickness = new Sync<float>(this, 0f);
        FaceDilate = new Sync<float>(this, 0f);
        FaceSoftness = new Sync<float>(this, 0f);
        Shimmer = new Sync<float>(this, 0f);
        ShimmerColor = new Sync<colorHDR>(this, colorHDR.White);
        AlphaClip = new Sync<bool>(this, true);
        AlphaCutoff = new Sync<float>(this, 0.5f);
        BlendMode = new Sync<BlendMode>(this, Assets.BlendMode.Alpha);
        Culling = new Sync<Culling>(this, Assets.Culling.None);
        ZWrite = new Sync<ZWrite>(this, Assets.ZWrite.Auto);
        ZTest = new Sync<ZTest>(this, Assets.ZTest.LessOrEqual);
        RenderQueue = new Sync<int>(this, 0);
        ColorMask = new Sync<ColorMask>(this, Assets.ColorMask.RGBA);
        StencilComparison = new Sync<StencilComparison>(this, Assets.StencilComparison.Always);
        StencilOperation = new Sync<StencilOperation>(this, Assets.StencilOperation.Keep);
        StencilID = new Sync<byte>(this, 0);
        StencilWriteMask = new Sync<byte>(this, byte.MaxValue);
        StencilReadMask = new Sync<byte>(this, byte.MaxValue);
        OffsetFactor = new Sync<float>(this, 0f);
        OffsetUnits = new Sync<float>(this, 0f);
        AutoBackgroundColor = new Sync<bool>(this, true);
        BackgroundColor = new Sync<colorHDR>(this, new colorHDR(0f, 0f, 0f, 0f));
    }

    public override void OnChanges()
    {
        base.OnChanges();
        LookChanged?.Invoke(this);
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        asset.SetBlendMode(BlendMode.Value);
        asset.SetCulling(Culling.Value);
        asset.SetTexture("Texture", DirectTexture ?? Texture.Asset);
        asset.SetFloat2("TextureScale", TextureScale.Value);
        asset.SetFloat2("TextureOffset", TextureOffset.Value);
        asset.SetColor("TintColor", TintColor.Value);
        asset.SetBool("UseVertexColor", UseVertexColor.Value);
        asset.SetFloat("PixelRange", PixelRange.Value);
        asset.SetBool("UseMSDF", UseMSDF.Value);
        asset.SetColor("OutlineColor", OutlineColor.Value);
        asset.SetFloat("OutlineThickness", OutlineThickness.Value);
        asset.SetFloat("FaceDilate", FaceDilate.Value);
        asset.SetFloat("FaceSoftness", FaceSoftness.Value);
        asset.SetFloat("Shimmer", Shimmer.Value);
        asset.SetColor("ShimmerColor", ShimmerColor.Value);
        asset.SetBool("AlphaClip", AlphaClip.Value);
        asset.SetFloat("AlphaCutoff", AlphaCutoff.Value);
        asset.SetInt("ZWrite", (int)ZWrite.Value);
        asset.SetInt("ZTest", (int)ZTest.Value);
        asset.SetInt("RenderQueue", RenderQueue.Value);
        asset.SetInt("ColorMask", (int)ColorMask.Value);
        asset.SetFloat("OffsetFactor", OffsetFactor.Value);
        asset.SetFloat("OffsetUnits", OffsetUnits.Value);
        asset.SetBool("UseBackgroundColor", !AutoBackgroundColor.Value);
        asset.SetColor("BackgroundColor", BackgroundColor.Value);
        bool depthOffset = OffsetFactor.Value != 0f || OffsetUnits.Value != 0f;
        _variantOn = MaterialVariantSource.Apply(asset,
            VariantSource(Culling.Value, ColorMask.Value, StencilComparison.Value, StencilOperation.Value,
                StencilID.Value, StencilWriteMask.Value, StencilReadMask.Value, ZWrite.Value, ZTest.Value, depthOffset),
            "res://Shaders/Text_Unlit.gdshader", _variantOn);
    }

    // stamp the glyphs only and fold masks into godots single stencil reference
    // non-Replace stores the cleared-buffer result and Less gets nearer-or-equal cos thats all the bloody depth test gives us - xlinka
    internal static string? VariantSource(Culling culling, ColorMask colorMask, StencilComparison comparison,
        StencilOperation operation, byte id, byte writeMask, byte readMask, ZWrite zWrite = Assets.ZWrite.Auto,
        ZTest zTest = Assets.ZTest.LessOrEqual, bool depthOffset = false)
    {
        bool never = comparison == Assets.StencilComparison.Never;
        bool enabled = !never && comparison != Assets.StencilComparison.Disabled;
        bool read = enabled && comparison != Assets.StencilComparison.Always;
        bool write = enabled && operation != Assets.StencilOperation.Keep;
        bool hidden = never || (colorMask & Assets.ColorMask.RGB) == Assets.ColorMask.None;
        bool depth = zWrite == Assets.ZWrite.On || (zWrite == Assets.ZWrite.Auto && !hidden);
        bool overAll = zTest is Assets.ZTest.Disabled or Assets.ZTest.Always;
        bool bias = depthOffset && !overAll;
        if (culling == Assets.Culling.None && !read && !write && !hidden && depth && !overAll && !bias)
            return null;

        var sb = new StringBuilder("shader_type spatial;\nrender_mode unshaded, blend_mix, ", 200);
        sb.Append(depth ? "depth_draw_always, " : "depth_draw_never, ");
        if (overAll)
            sb.Append("depth_test_disabled, ");
        sb.Append(culling switch
        {
            Assets.Culling.Back => "cull_front",
            Assets.Culling.Front => "cull_back",
            _ => "cull_disabled",
        }).Append(";\n");
        if (read || write)
        {
            int reference = read ? id & readMask : StoredValue(operation, id) & writeMask;
            sb.Append("stencil_mode ");
            if (read)
                sb.Append("read, ");
            if (write)
                sb.Append("write, ");
            sb.Append(CompareMode(comparison)).Append(", ").Append(reference).Append(";\n");
        }
        if (write)
            sb.Append("#define TEXT_STAMP\n");
        if (hidden)
            sb.Append("#define TEXT_HIDDEN\n");
        if (bias)
            sb.Append("#define DEPTH_OFFSET\n");
        sb.Append("#include \"res://Shaders/Text_Unlit_Core.gdshaderinc\"\n");
        return sb.ToString();
    }

    private static int StoredValue(StencilOperation operation, byte id) => operation switch
    {
        Assets.StencilOperation.Zero => 0,
        Assets.StencilOperation.IncrementSaturate or Assets.StencilOperation.IncrementWrap => 1,
        Assets.StencilOperation.DecrementSaturate => 0,
        Assets.StencilOperation.DecrementWrap or Assets.StencilOperation.Invert => 255,
        _ => id
    };

    private static string CompareMode(StencilComparison comparison) => comparison switch
    {
        Assets.StencilComparison.Less => "compare_less",
        Assets.StencilComparison.Equal => "compare_equal",
        Assets.StencilComparison.LessOrEqual => "compare_less_or_equal",
        Assets.StencilComparison.Greater => "compare_greater",
        Assets.StencilComparison.NotEqual => "compare_not_equal",
        Assets.StencilComparison.GreaterOrEqual => "compare_greater_or_equal",
        _ => "compare_always"
    };
}
