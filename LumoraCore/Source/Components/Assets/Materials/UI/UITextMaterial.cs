// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

// atlas goes in through DirectTexture, MSDF UI_Text shader. PixelRange must match the value baked into the atlas -xlinka
[ComponentCategory("Assets/Materials/UI")]
public class UITextMaterial : MaterialProvider, ICommonMaterial
{
    [Group("Texture")]
    [OldName("Texture")]
    public readonly AssetRef<TextureAsset> GlyphAtlas;
    [OldName("TextureScale")]
    public readonly Sync<float2> Tiling;
    [OldName("TextureOffset")]
    public readonly Sync<float2> TilingOffset;
    [Group("Tint")]
    [OldName("TintColor")]
    public readonly Sync<colorHDR> BaseColor;
    public readonly Sync<bool> UseVertexColor;
    [Group("MSDF")]
    public readonly Sync<float> PixelRange;
    public readonly Sync<bool> UseMSDF;
    // MSDF only. thickness/dilate in distance-field units, 0.5 spans the whole PixelRange so 0.2 = ~1.6 atlas texels
    // at range 8
    // dilate pushes the face edge out, outline is a ring outside the dilated face. 0 = off -xlinka
    [Group("Outline")]
    public readonly Sync<colorHDR> OutlineColor;
    [OldName("OutlineThickness")]
    public readonly Sync<float> OutlineWidth;
    [Group("Face")]
    [OldName("FaceDilate")]
    public readonly Sync<float> Weight;
    // softness widens edge smoothing past the ~1px screen AA for glow/soft text
    // underlay = drop shadow, the field resampled at ShadowOffset in atlas texels behind the glyph. alpha 0 = off -xlinka
    [OldName("FaceSoftness")]
    public readonly Sync<float> EdgeSoftness;
    [Group("Shadow")]
    [OldName("UnderlayColor")]
    public readonly Sync<colorHDR> ShadowColor;
    [OldName("UnderlayOffset")]
    public readonly Sync<float2> ShadowOffset;
    [OldName("UnderlaySoftness")]
    public readonly Sync<float> ShadowSoftness;
    [Group("Alpha")]
    [OldName("AlphaClip")]
    public readonly Sync<bool> UseAlphaCutoff;
    public readonly Sync<float> AlphaCutoff;
    [Group("Rendering")]
    public readonly Sync<BlendMode> BlendMode;
    // hidden, canvas winding picks the visible side so nothing uses this
    [HideInInspector]
    public readonly Sync<Culling> Culling;
    [OldName("ZWrite")]
    public readonly Sync<ZWrite> DepthWrite;
    [OldName("ZTest")]
    public readonly Sync<ZTest> DepthTest;
    public readonly Sync<int> RenderQueue;
    [Group("Clipping")]
    [OldName("Rect")]
    public readonly Sync<Rect> ClipRect;
    [OldName("RectClip")]
    public readonly Sync<bool> UseClipRect;
    public readonly Sync<float2> ClipOffset;
    [Group("Masking")]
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

    // same DirectTexture override as UIUnlitMaterial, transient atlas with no provider component, bound without an
    // AssetRef -xlinka
    public TextureAsset DirectTexture { get; set; } = null!;

    public override bool UseLoadingPlaceholder => false;

    protected override MaterialType MaterialType => MaterialType.UIText;

    public colorHDR Color
    {
        get => BaseColor.Value;
        set => BaseColor.Value = value;
    }

    public IAssetProvider<TextureAsset> MainTexture
    {
        get => GlyphAtlas.Target;
        set => GlyphAtlas.Target = value;
    }

    public UITextMaterial()
    {
        GlyphAtlas = new AssetRef<TextureAsset>(this);
        Tiling = new Sync<float2>(this, float2.One);
        TilingOffset = new Sync<float2>(this, float2.Zero);
        BaseColor = new Sync<colorHDR>(this, colorHDR.White);
        UseVertexColor = new Sync<bool>(this, true);
        PixelRange = new Sync<float>(this, 8f);
        UseMSDF = new Sync<bool>(this, false);
        OutlineColor = new Sync<colorHDR>(this, new colorHDR(0f, 0f, 0f, 1f));
        OutlineWidth = new Sync<float>(this, 0f);
        Weight = new Sync<float>(this, 0f);
        EdgeSoftness = new Sync<float>(this, 0f);
        ShadowColor = new Sync<colorHDR>(this, new colorHDR(0f, 0f, 0f, 0f));
        ShadowOffset = new Sync<float2>(this, float2.Zero);
        ShadowSoftness = new Sync<float>(this, 0f);
        UseAlphaCutoff = new Sync<bool>(this, true);
        // SDF-style edge, smoothstep over the half-coverage threshold with fwidth = ~1px screen edge at any
        // distance/angle
        // soft-alphaing the whole coverage blurs to shit under minification -xlinka
        AlphaCutoff = new Sync<float>(this, 0.5f);
        BlendMode = new Sync<BlendMode>(this, Assets.BlendMode.Alpha);
        Culling = new Sync<Culling>(this, Assets.Culling.None);
        DepthWrite = new Sync<ZWrite>(this, Assets.ZWrite.Off);
        DepthTest = new Sync<ZTest>(this, Assets.ZTest.LessOrEqual);
        // 3010 so godots transparent sort draws text AFTER the panel/header/button backgrounds in the same chunk
        // backgrounds are 3000, see DrawBatch.FallbackMaterial -xlinka
        RenderQueue = new Sync<int>(this, 3010);
        ClipRect = new Sync<Rect>(this, Lumora.Core.Math.Rect.Zero);
        UseClipRect = new Sync<bool>(this, false);
        ClipOffset = new Sync<float2>(this, float2.Zero);
        ColorWriteMask = new Sync<ColorMask>(this, Assets.ColorMask.RGBA);
        StencilCompare = new Sync<StencilComparison>(this, Assets.StencilComparison.Always);
        StencilAction = new Sync<StencilOperation>(this, Assets.StencilOperation.Keep);
        StencilReference = new Sync<byte>(this, 0);
        StencilWriteMask = new Sync<byte>(this, byte.MaxValue);
        StencilReadMask = new Sync<byte>(this, byte.MaxValue);
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        var rect = ClipRect.Value;

        asset.SetBlendMode(BlendMode.Value);
        asset.SetCulling(Culling.Value);
        asset.SetTexture("Texture", DirectTexture ?? GlyphAtlas.Asset);
        asset.SetFloat2("TextureScale", Tiling.Value);
        asset.SetFloat2("TextureOffset", TilingOffset.Value);
        asset.SetColor("TintColor", BaseColor.Value);
        asset.SetBool("UseVertexColor", UseVertexColor.Value);
        asset.SetFloat("PixelRange", PixelRange.Value);
        asset.SetBool("UseMSDF", UseMSDF.Value);
        asset.SetColor("OutlineColor", OutlineColor.Value);
        asset.SetFloat("OutlineThickness", OutlineWidth.Value);
        asset.SetFloat("FaceDilate", Weight.Value);
        asset.SetFloat("FaceSoftness", EdgeSoftness.Value);
        asset.SetColor("UnderlayColor", ShadowColor.Value);
        asset.SetFloat2("UnderlayOffset", ShadowOffset.Value);
        asset.SetFloat("UnderlaySoftness", ShadowSoftness.Value);
        asset.SetBool("AlphaClip", UseAlphaCutoff.Value);
        asset.SetFloat("AlphaCutoff", AlphaCutoff.Value);
        asset.SetInt("ZWrite", (int)DepthWrite.Value);
        asset.SetInt("ZTest", (int)DepthTest.Value);
        asset.SetInt("RenderQueue", RenderQueue.Value);
        asset.SetFloat4("Rect", new float4(rect.xMin, rect.yMin, rect.xMax, rect.yMax));
        asset.SetBool("RectClip", UseClipRect.Value);
        asset.SetFloat2("ClipOffset", ClipOffset.Value);
        asset.SetInt("ColorMask", (int)ColorWriteMask.Value);
        asset.SetInt("StencilComparison", (int)StencilCompare.Value);
        asset.SetInt("StencilOperation", (int)StencilAction.Value);
        asset.SetInt("StencilID", StencilReference.Value);
        asset.SetInt("StencilWriteMask", StencilWriteMask.Value);
        asset.SetInt("StencilReadMask", StencilReadMask.Value);
    }
}
