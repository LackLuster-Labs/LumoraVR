// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

[ComponentCategory("Assets/Materials/UI")]
public class DualColorMaterial : MaterialProvider, ICommonMaterial
{
    [OldName("TextureScale")]
    public readonly Sync<float2> Tiling;
    [OldName("TextureOffset")]
    public readonly Sync<float2> TilingOffset;

    // at texture luminance 0
    [OldName("TintColor")]
    public readonly Sync<colorHDR> BaseColor;
    // at texture luminance 1
    public readonly Sync<colorHDR> SecondColor;

    [OldName("Texture")]
    public readonly AssetRef<TextureAsset> BaseTexture;

    public readonly Sync<bool> UseVertexColor;
    public readonly Sync<BlendMode> BlendMode;
    public readonly Sync<float> AlphaCutoff;
    // hidden, canvas winding picks the side same as canvas text so nothing reads this
    [HideInInspector]
    public readonly Sync<Culling> Culling;
    public readonly Sync<int> RenderQueue;

    protected override MaterialType MaterialType => MaterialType.UIDualColor;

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

    public DualColorMaterial()
    {
        Tiling = new Sync<float2>(this, float2.One);
        TilingOffset = new Sync<float2>(this, float2.Zero);
        BaseColor = new Sync<colorHDR>(this, colorHDR.Black);
        SecondColor = new Sync<colorHDR>(this, colorHDR.White);
        BaseTexture = new AssetRef<TextureAsset>(this);
        UseVertexColor = new Sync<bool>(this, true);
        BlendMode = new Sync<BlendMode>(this, Assets.BlendMode.Transparent);
        AlphaCutoff = new Sync<float>(this, 0.5f);
        Culling = new Sync<Culling>(this, Assets.Culling.None);
        RenderQueue = new Sync<int>(this, -1);
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        var textureAsset = BaseTexture.Asset;

        asset.SetBlendMode(BlendMode.Value);
        asset.SetCulling(Culling.Value);
        asset.SetFloat("AlphaCutoff", AlphaCutoff.Value);
        asset.SetBool("AlphaClip", BlendMode.Value == Assets.BlendMode.Cutout);
        asset.SetBool("UseVertexColor", UseVertexColor.Value);
        asset.SetFloat("RenderQueue", RenderQueue.Value);

        asset.SetFloat2("TextureScale", Tiling.Value);
        asset.SetFloat2("TextureOffset", TilingOffset.Value);

        asset.SetColor("TintColor", BaseColor.Value);     // -> albedo_color
        asset.SetColor("SecondColor", SecondColor.Value); // -> second_color
        asset.SetTexture("Texture", textureAsset!);        // -> albedo_texture (+ use_albedo_texture)
    }
}
