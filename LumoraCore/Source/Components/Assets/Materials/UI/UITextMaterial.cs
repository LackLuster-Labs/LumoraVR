// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

// atlas goes in through DirectTexture, MSDF UI_Text shader. PixelRange must match the value baked into the atlas -xlinka
[ComponentCategory("Assets/Materials/UI/Text")]
public class UITextMaterial : MaterialProvider, ICommonMaterial
{
    [Group("Texture")]
    public readonly AssetRef<TextureAsset> Texture;
    public readonly Sync<float2> TextureScale;
    public readonly Sync<float2> TextureOffset;
    [Group("Tint")]
    public readonly Sync<colorHDR> TintColor;
    public readonly Sync<bool> UseVertexColor;
    [Group("MSDF")]
    public readonly Sync<float> PixelRange;
    public readonly Sync<bool> UseMSDF;
    // MSDF only. thickness/dilate in distance-field units, 0.5 spans the whole PixelRange so 0.2 = ~1.6 atlas texels
    // at range 8
    // dilate pushes the face edge out, outline is a ring outside the dilated face. 0 = off -xlinka
    [Group("Outline")]
    public readonly Sync<colorHDR> OutlineColor;
    public readonly Sync<float> OutlineThickness;
    [Group("Face")]
    public readonly Sync<float> FaceDilate;
    // softness widens edge smoothing past the ~1px screen AA for glow/soft text
    // underlay = drop shadow, the field resampled at UnderlayOffset in atlas texels behind the glyph. alpha 0 = off -xlinka
    public readonly Sync<float> FaceSoftness;
    [Group("Underlay")]
    public readonly Sync<colorHDR> UnderlayColor;
    public readonly Sync<float2> UnderlayOffset;
    public readonly Sync<float> UnderlaySoftness;
    [Group("Alpha")]
    public readonly Sync<bool> AlphaClip;
    public readonly Sync<float> AlphaCutoff;
    [Group("Rendering")]
    public readonly Sync<BlendMode> BlendMode;
    // hidden, canvas winding picks the visible side so nothing uses this
    [HideInInspector]
    public readonly Sync<Culling> Culling;
    public readonly Sync<ZWrite> ZWrite;
    public readonly Sync<ZTest> ZTest;
    public readonly Sync<int> RenderQueue;
    [Group("Clipping")]
    public readonly Sync<Rect> Rect;
    public readonly Sync<bool> RectClip;
    public readonly Sync<float2> ClipOffset;
    [Group("Masking")]
    public readonly Sync<ColorMask> ColorMask;
    public readonly Sync<StencilComparison> StencilComparison;
    public readonly Sync<StencilOperation> StencilOperation;
    public readonly Sync<byte> StencilID;
    public readonly Sync<byte> StencilWriteMask;
    public readonly Sync<byte> StencilReadMask;

    // same DirectTexture override as UIUnlitMaterial, transient atlas with no provider component, bound without an
    // AssetRef -xlinka
    public TextureAsset DirectTexture { get; set; } = null!;

    public override bool UseLoadingPlaceholder => false;

    protected override MaterialType MaterialType => MaterialType.UI_Text;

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

    public UITextMaterial()
    {
        Texture = new AssetRef<TextureAsset>(this);
        TextureScale = new Sync<float2>(this, float2.One);
        TextureOffset = new Sync<float2>(this, float2.Zero);
        TintColor = new Sync<colorHDR>(this, colorHDR.White);
        UseVertexColor = new Sync<bool>(this, true);
        PixelRange = new Sync<float>(this, 8f);
        UseMSDF = new Sync<bool>(this, false);
        OutlineColor = new Sync<colorHDR>(this, new colorHDR(0f, 0f, 0f, 1f));
        OutlineThickness = new Sync<float>(this, 0f);
        FaceDilate = new Sync<float>(this, 0f);
        FaceSoftness = new Sync<float>(this, 0f);
        UnderlayColor = new Sync<colorHDR>(this, new colorHDR(0f, 0f, 0f, 0f));
        UnderlayOffset = new Sync<float2>(this, float2.Zero);
        UnderlaySoftness = new Sync<float>(this, 0f);
        AlphaClip = new Sync<bool>(this, true);
        // SDF-style edge, smoothstep over the half-coverage threshold with fwidth = ~1px screen edge at any
        // distance/angle
        // soft-alphaing the whole coverage blurs to shit under minification -xlinka
        AlphaCutoff = new Sync<float>(this, 0.5f);
        BlendMode = new Sync<BlendMode>(this, Assets.BlendMode.Alpha);
        Culling = new Sync<Culling>(this, Assets.Culling.None);
        ZWrite = new Sync<ZWrite>(this, Assets.ZWrite.Off);
        ZTest = new Sync<ZTest>(this, Assets.ZTest.LessOrEqual);
        // 3010 so godots transparent sort draws text AFTER the panel/header/button backgrounds in the same chunk
        // backgrounds are 3000, see GraphicsChunk.GetDefaultUIMaterial -xlinka
        RenderQueue = new Sync<int>(this, 3010);
        Rect = new Sync<Rect>(this, Lumora.Core.Math.Rect.Zero);
        RectClip = new Sync<bool>(this, false);
        ClipOffset = new Sync<float2>(this, float2.Zero);
        ColorMask = new Sync<ColorMask>(this, Assets.ColorMask.RGBA);
        StencilComparison = new Sync<StencilComparison>(this, Assets.StencilComparison.Always);
        StencilOperation = new Sync<StencilOperation>(this, Assets.StencilOperation.Keep);
        StencilID = new Sync<byte>(this, 0);
        StencilWriteMask = new Sync<byte>(this, byte.MaxValue);
        StencilReadMask = new Sync<byte>(this, byte.MaxValue);
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        var rect = Rect.Value;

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
        asset.SetColor("UnderlayColor", UnderlayColor.Value);
        asset.SetFloat2("UnderlayOffset", UnderlayOffset.Value);
        asset.SetFloat("UnderlaySoftness", UnderlaySoftness.Value);
        asset.SetBool("AlphaClip", AlphaClip.Value);
        asset.SetFloat("AlphaCutoff", AlphaCutoff.Value);
        asset.SetInt("ZWrite", (int)ZWrite.Value);
        asset.SetInt("ZTest", (int)ZTest.Value);
        asset.SetInt("RenderQueue", RenderQueue.Value);
        asset.SetFloat4("Rect", new float4(rect.xMin, rect.yMin, rect.xMax, rect.yMax));
        asset.SetBool("RectClip", RectClip.Value);
        asset.SetFloat2("ClipOffset", ClipOffset.Value);
        asset.SetInt("ColorMask", (int)ColorMask.Value);
        asset.SetInt("StencilComparison", (int)StencilComparison.Value);
        asset.SetInt("StencilOperation", (int)StencilOperation.Value);
        asset.SetInt("StencilID", StencilID.Value);
        asset.SetInt("StencilWriteMask", StencilWriteMask.Value);
        asset.SetInt("StencilReadMask", StencilReadMask.Value);
    }
}
