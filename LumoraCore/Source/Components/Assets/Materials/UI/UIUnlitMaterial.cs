// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Text;
using Lumora.Core.Math;

namespace Lumora.Core.Assets;

[ComponentCategory("Assets/Materials/UI")]
public class UIUnlitMaterial : MaterialProvider, ICommonMaterial
{
    [OldName("Texture")]
    public readonly AssetRef<TextureAsset> BaseTexture;
    [OldName("TextureScale")]
    public readonly Sync<float2> Tiling;
    [OldName("TextureOffset")]
    public readonly Sync<float2> TilingOffset;
    [OldName("TintColor")]
    public readonly Sync<colorHDR> BaseColor;
    public readonly Sync<bool> UseVertexColor;
    [OldName("AlphaClip")]
    public readonly Sync<bool> UseAlphaCutoff;
    public readonly Sync<float> AlphaCutoff;
    public readonly Sync<BlendMode> BlendMode;
    public readonly Sync<Culling> Culling;
    [OldName("ZWrite")]
    public readonly Sync<ZWrite> DepthWrite;
    [OldName("ZTest")]
    public readonly Sync<ZTest> DepthTest;
    public readonly Sync<int> RenderQueue;
    [OldName("Rect")]
    public readonly Sync<Rect> ClipRect;
    [OldName("RectClip")]
    public readonly Sync<bool> UseClipRect;
    public readonly Sync<float2> ClipOffset;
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
    // mask alpha cuts the main texture, own scale/offset on the quad
    public readonly AssetRef<TextureAsset> MaskTexture;
    [OldName("MaskScale")]
    public readonly Sync<float2> MaskTiling;
    [OldName("MaskOffset")]
    public readonly Sync<float2> MaskTilingOffset;
    public readonly Sync<UIMaskMode> MaskMode;
    // depth bias, Factor scales the depth slope, Units the smallest depth step. negative pulls toward the camera,
    // both 0 = off
    [OldName("OffsetFactor")]
    public readonly Sync<float> DepthOffsetSlope;
    [OldName("OffsetUnits")]
    public readonly Sync<float> DepthOffsetUnits;
    // with the depth test skipped, parts behind opaque world surfaces get multiplied by HiddenTint so a panel seen
    // through a wall looks behind it
    public readonly Sync<bool> TintHidden;
    public readonly Sync<colorHDR> HiddenTint;
    public readonly Sync<UITextureMode> TextureMode;
    // on a frame sheet or animated texture it plays it, off holds the first frame
    public readonly Sync<bool> PlayFrames;

    private bool _variantOn;

    public override bool UseLoadingPlaceholder => false;

    protected override MaterialType MaterialType => MaterialType.UIUnlit;

    // bypasses the AssetRef chain for text submeshes, the font atlas is a transient TextureAsset with no provider
    // component
    // goes straight into the material, not a property block -xlinka
    public TextureAsset DirectTexture { get; set; } = null!;

    public colorHDR Color
    {
        get => BaseColor.Value;
        set => BaseColor.Value = value;
    }

    public IAssetProvider<TextureAsset> MainTexture
    {
        get => BaseTexture.Target;
        set => BaseTexture.Target = value;
    }

    public UIUnlitMaterial()
    {
        BaseTexture = new AssetRef<TextureAsset>(this);
        Tiling = new Sync<float2>(this, float2.One);
        TilingOffset = new Sync<float2>(this, float2.Zero);
        BaseColor = new Sync<colorHDR>(this, colorHDR.White);
        UseVertexColor = new Sync<bool>(this, true);
        UseAlphaCutoff = new Sync<bool>(this, false);
        AlphaCutoff = new Sync<float>(this, 0.01f);
        BlendMode = new Sync<BlendMode>(this, Assets.BlendMode.Alpha);
        Culling = new Sync<Culling>(this, Assets.Culling.None);
        DepthWrite = new Sync<ZWrite>(this, Assets.ZWrite.Auto);
        DepthTest = new Sync<ZTest>(this, Assets.ZTest.LessOrEqual);
        RenderQueue = new Sync<int>(this, -1);
        ClipRect = new Sync<Rect>(this, Lumora.Core.Math.Rect.Zero);
        UseClipRect = new Sync<bool>(this, false);
        ClipOffset = new Sync<float2>(this, float2.Zero);
        ColorWriteMask = new Sync<ColorMask>(this, Assets.ColorMask.RGBA);
        StencilCompare = new Sync<StencilComparison>(this, Assets.StencilComparison.Always);
        StencilAction = new Sync<StencilOperation>(this, Assets.StencilOperation.Keep);
        StencilReference = new Sync<byte>(this, 0);
        StencilWriteMask = new Sync<byte>(this, byte.MaxValue);
        StencilReadMask = new Sync<byte>(this, byte.MaxValue);
        MaskTexture = new AssetRef<TextureAsset>(this);
        MaskTiling = new Sync<float2>(this, float2.One);
        MaskTilingOffset = new Sync<float2>(this, float2.Zero);
        MaskMode = new Sync<UIMaskMode>(this, UIMaskMode.Multiply);
        DepthOffsetSlope = new Sync<float>(this, 0f);
        DepthOffsetUnits = new Sync<float>(this, 0f);
        TintHidden = new Sync<bool>(this, false);
        HiddenTint = new Sync<colorHDR>(this, new colorHDR(1f, 1f, 1f, 0.73f));
        TextureMode = new Sync<UITextureMode>(this, UITextureMode.Color);
        PlayFrames = new Sync<bool>(this, true);
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        var rect = ClipRect.Value;

        asset.SetBlendMode(BlendMode.Value);
        asset.SetCulling(Culling.Value);
        asset.SetTexture("Texture", DirectTexture ?? BaseTexture.Asset);
        if (!PlayFrames.Value)
            asset.SetInt("FrameCount", 1);
        asset.SetFloat2("TextureScale", Tiling.Value);
        asset.SetFloat2("TextureOffset", TilingOffset.Value);
        asset.SetColor("TintColor", BaseColor.Value);
        asset.SetBool("UseVertexColor", UseVertexColor.Value);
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
        asset.SetTexture("MaskTexture", MaskTexture.Asset);
        asset.SetFloat2("MaskScale", MaskTiling.Value);
        asset.SetFloat2("MaskOffset", MaskTilingOffset.Value);
        asset.SetInt("MaskMode", (int)MaskMode.Value);
        asset.SetFloat("OffsetFactor", DepthOffsetSlope.Value);
        asset.SetFloat("OffsetUnits", DepthOffsetUnits.Value);
        asset.SetColor("HiddenTint", HiddenTint.Value);
        asset.SetInt("TextureMode", (int)TextureMode.Value);

        // stencil variants have their own fixed shader
        if (MaterialType == MaterialType.UIUnlit)
        {
            bool depthOffset = DepthOffsetSlope.Value != 0f || DepthOffsetUnits.Value != 0f;
            _variantOn = MaterialVariantSource.Apply(asset,
                VariantSource(Culling.Value, DepthWrite.Value, DepthTest.Value, depthOffset, TintHidden.Value, BlendMode.Value),
                ShippedFile(DepthWrite.Value, DepthTest.Value), _variantOn);
        }
    }

    // culling counts from the reading side, Helio winds that as godots back face so Back is cull_front, yes really -xlinka
    internal static string? VariantSource(Culling culling, ZWrite zWrite, ZTest zTest, bool depthOffset, bool tintHidden = false,
        BlendMode blend = Assets.BlendMode.Alpha)
    {
        bool overlay = zTest is Assets.ZTest.Disabled or Assets.ZTest.Always;
        bool writes = zWrite == Assets.ZWrite.On;
        // add and multiply are compile-time render modes too and no shipped file has them, a sky dome adding its stars
        // drew as a black shell over the sky in plain mix - xlinka
        bool layered = blend is Assets.BlendMode.Additive or Assets.BlendMode.Multiply;
        if (!layered && !depthOffset && !tintHidden && (overlay || (writes && culling == Assets.Culling.None) || (!writes && culling == Assets.Culling.Back)))
            return null;

        var sb = new StringBuilder("shader_type spatial;\nrender_mode unshaded, ", 160);
        sb.Append(blend switch
        {
            Assets.BlendMode.Additive => "blend_add, ",
            Assets.BlendMode.Multiply => "blend_mul, ",
            _ => "blend_mix, ",
        });
        sb.Append(writes ? "depth_draw_always" : "depth_draw_never");
        // over everything means over the fog too, same as UI_UnlitOverlay
        if (overlay)
            sb.Append(", depth_test_disabled, fog_disabled");
        sb.Append(", ").Append(overlay ? "cull_disabled" : culling switch
        {
            Assets.Culling.Back => "cull_front",
            Assets.Culling.Front => "cull_back",
            _ => "cull_disabled",
        }).Append(";\n");
        if (tintHidden)
            sb.Append("#define HIDDEN_TINT\n");
        if (depthOffset)
            sb.Append("#define DEPTH_OFFSET\n");
        else if (writes)
            sb.Append("#define BACKING_PUSH\n");
        sb.Append("#include \"res://Shaders/UI_Unlit_Core.gdshaderinc\"\n");
        return sb.ToString();
    }

    internal static string ShippedFile(ZWrite zWrite, ZTest zTest)
        => zTest is Assets.ZTest.Disabled or Assets.ZTest.Always ? "res://Shaders/UI_UnlitOverlay.gdshader"
            : zWrite == Assets.ZWrite.On ? "res://Shaders/UI_UnlitZWrite.gdshader"
            : "res://Shaders/UI_Unlit.gdshader";
}
