// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

// samples by view space normal, scene lights do nothing to it
[ComponentCategory("Assets/Materials/Unlit")]
public class UnlitMatcapMaterial : MaterialProvider, ICommonMaterial
{
    // without it, the surface is flat tint
    [Group("Matcap")]
    [OldName("Matcap")]
    public readonly AssetRef<TextureAsset> MatcapTexture;

    [Group("Matcap")]
    [OldName("TintColor")]
    public readonly Sync<colorHDR> BaseColor;

    // scale/offset on the view-normal lookup into the matcap, 0..1 on both axes
    [Group("Matcap")]
    [OldName("MatcapScale")]
    public readonly Sync<float2> MatcapTiling;

    [Group("Matcap")]
    [OldName("MatcapOffset")]
    public readonly Sync<float2> MatcapTilingOffset;

    // multiplied over the matcap result, for a base albedo or a decal sheet
    [Group("Base")]
    public readonly AssetRef<TextureAsset> BaseTexture;

    [Group("Base")]
    [OldName("TextureScale")]
    public readonly Sync<float2> Tiling;

    [Group("Base")]
    [OldName("TextureOffset")]
    public readonly Sync<float2> TilingOffset;

    [Group("Normal")]
    [OldName("NormalMap")]
    public readonly AssetRef<TextureAsset> NormalTexture;

    [Group("Normal")]
    [Range(0f, 4f, "0.00")]
    [OldName("NormalScale")]
    public readonly Sync<float> NormalStrength;

    [Group("Rendering")]
    [OldName("AlphaClip")]
    public readonly Sync<bool> UseAlphaCutoff;

    [Group("Rendering")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> AlphaCutoff;

    [Group("Rendering")]
    public readonly Sync<int> RenderQueue;

    // Alpha = blended with a depth pre-pass, the default, Opaque and Cutout stay in the opaque pass and drop alpha
    // but UseAlphaCutoff still cuts
    // additive and multiply write no depth
    [Group("Rendering")]
    public readonly Sync<BlendMode> BlendMode;

    // shipped file culls back faces, front or both go through generated source
    [Group("Rendering")]
    public readonly Sync<Culling> Culling;

    // last update swapped the shipped file for a generated shader
    private bool _generatedVariant;

    protected override MaterialType MaterialType => MaterialType.Matcap;

    public colorHDR Color
    {
        get => BaseColor.Value;
        set => BaseColor.Value = value;
    }

    public IAssetProvider<TextureAsset> MainTexture
    {
        get => MatcapTexture.Target;
        set => MatcapTexture.Target = value;
    }

    public UnlitMatcapMaterial()
    {
        MatcapTexture = new AssetRef<TextureAsset>(this);
        BaseColor = new Sync<colorHDR>(this, colorHDR.White);
        MatcapTiling = new Sync<float2>(this, float2.One);
        MatcapTilingOffset = new Sync<float2>(this, float2.Zero);
        BaseTexture = new AssetRef<TextureAsset>(this);
        Tiling = new Sync<float2>(this, float2.One);
        TilingOffset = new Sync<float2>(this, float2.Zero);
        NormalTexture = new AssetRef<TextureAsset>(this);
        NormalStrength = new Sync<float>(this, 1f);
        UseAlphaCutoff = new Sync<bool>(this, false);
        AlphaCutoff = new Sync<float>(this, 0.5f);
        RenderQueue = new Sync<int>(this, -1);
        BlendMode = new Sync<BlendMode>(this, Assets.BlendMode.Alpha);
        Culling = new Sync<Culling>(this, Assets.Culling.Back);
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        asset.SetBlendMode(BlendMode.Value);
        asset.SetCulling(Culling.Value);
        _generatedVariant = MaterialVariantSource.Apply(asset, VariantSource(BlendMode.Value, Culling.Value),
            "res://Shaders/Mat_Matcap.gdshader", _generatedVariant);

        asset.SetTexture("MatcapTexture", MatcapTexture.Asset);
        asset.SetBool("UseMatcapTexture", MatcapTexture.Asset != null);
        asset.SetColor("TintColor", BaseColor.Value);
        asset.SetFloat2("MatcapScale", MatcapTiling.Value);
        asset.SetFloat2("MatcapOffset", MatcapTilingOffset.Value);

        asset.SetTexture("BaseTexture", BaseTexture.Asset);
        asset.SetBool("UseBaseTexture", BaseTexture.Asset != null);
        asset.SetFloat2("TextureScale", Tiling.Value);
        asset.SetFloat2("TextureOffset", TilingOffset.Value);

        asset.SetTexture("NormalMap", NormalTexture.Asset);
        asset.SetBool("UseNormalMap", NormalTexture.Asset != null);
        asset.SetFloat("NormalScale", NormalStrength.Value);

        asset.SetBool("AlphaClip", UseAlphaCutoff.Value);
        asset.SetFloat("AlphaCutoff", AlphaCutoff.Value);
        asset.SetInt("RenderQueue", RenderQueue.Value);
    }

    // null for Alpha with back culling, the shipped state
    private static string? VariantSource(BlendMode blend, Culling culling)
    {
        if (blend == Assets.BlendMode.Alpha && culling == Assets.Culling.Back)
            return null;
        bool blended = RenderModeText.IsBlended(blend);
        string depth = blend switch
        {
            Assets.BlendMode.Additive or Assets.BlendMode.Multiply => ", depth_draw_never",
            Assets.BlendMode.Alpha or Assets.BlendMode.Transparent => ", depth_prepass_alpha",
            _ => string.Empty,
        };
        return "shader_type spatial;\nrender_mode unshaded, " + RenderModeText.Blend(blend) + depth + ", " + RenderModeText.Cull(culling) + ";\n"
            + (blended ? "#define TRANSPARENT_PASS\n" : string.Empty)
            + "#include \"res://Shaders/Matcap_Core.gdshaderinc\"\n";
    }
}
