// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Assets;

[ComponentCategory("Assets/Materials/Toon")]
public class FlatToonMaterial : MaterialProvider, ICommonMaterial
{
    [Group("Base")]
    [OldName("AlbedoColor")]
    public readonly Sync<colorHDR> BaseColor;

    [Group("Base")]
    [OldName("AlbedoTexture")]
    public readonly AssetRef<TextureAsset> BaseTexture;

    [Group("Base")]
    [OldName("TextureScale")]
    public readonly Sync<float2> Tiling;

    [Group("Base")]
    [OldName("TextureOffset")]
    public readonly Sync<float2> TilingOffset;

    // multiplies albedo where no light reaches the surface
    [Group("Shading")]
    public readonly Sync<colorHDR> ShadeColor;

    // 1 gives the hard two-tone look
    [Group("Shading")]
    [Range(1f, 8f, "0")]
    public readonly Sync<int> Steps;

    // wrapped N.L half-lambert units
    [Group("Shading")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> ShadeThreshold;

    // not pixels, so it doesn't change with distance
    [Group("Shading")]
    [Range(0.001f, 0.5f, "0.000")]
    public readonly Sync<float> ShadeSoftness;

    // replaces the band quantiser outright when set, wrapped N.L drives U
    [Group("Shading")]
    public readonly AssetRef<TextureAsset> RampTexture;

    [Group("Rim")]
    public readonly Sync<colorHDR> RimColor;

    [Group("Rim")]
    [Range(0.5f, 16f, "0.0")]
    public readonly Sync<float> RimPower;

    [Group("Outline")]
    public readonly Sync<colorHDR> OutlineColor;

    // metres at one metre from the camera, 0 removes the outline pass
    [Group("Outline")]
    [Range(0f, 0.1f, "0.000")]
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> OutlineWidth;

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

    protected override MaterialType MaterialType => MaterialType.FlatToon;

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

    public FlatToonMaterial()
    {
        BaseColor = new Sync<colorHDR>(this, colorHDR.White);
        BaseTexture = new AssetRef<TextureAsset>(this);
        Tiling = new Sync<float2>(this, float2.One);
        TilingOffset = new Sync<float2>(this, float2.Zero);
        ShadeColor = new Sync<colorHDR>(this, new colorHDR(0.4f, 0.42f, 0.55f, 1f));
        Steps = new Sync<int>(this, 2);
        ShadeThreshold = new Sync<float>(this, 0.5f);
        ShadeSoftness = new Sync<float>(this, 0.03f);
        RampTexture = new AssetRef<TextureAsset>(this);
        RimColor = new Sync<colorHDR>(this, colorHDR.Black);
        RimPower = new Sync<float>(this, 4f);
        OutlineColor = new Sync<colorHDR>(this, colorHDR.Black);
        OutlineWidth = new Sync<float>(this, 0f);
        NormalTexture = new AssetRef<TextureAsset>(this);
        NormalStrength = new Sync<float>(this, 1f);
        UseAlphaCutoff = new Sync<bool>(this, false);
        AlphaCutoff = new Sync<float>(this, 0.5f);
        RenderQueue = new Sync<int>(this, -1);
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        asset.SetColor("AlbedoColor", BaseColor.Value);
        asset.SetTexture("AlbedoTexture", BaseTexture.Asset);
        asset.SetFloat2("TextureScale", Tiling.Value);
        asset.SetFloat2("TextureOffset", TilingOffset.Value);

        asset.SetColor("ShadeColor", ShadeColor.Value);
        asset.SetInt("Steps", System.Math.Clamp(Steps.Value, 1, 8));
        asset.SetFloat("ShadeThreshold", ShadeThreshold.Value);
        asset.SetFloat("ShadeSoftness", ShadeSoftness.Value);
        asset.SetTexture("RampTexture", RampTexture.Asset);
        asset.SetBool("UseRampTexture", RampTexture.Asset != null);

        asset.SetColor("RimColor", RimColor.Value);
        asset.SetFloat("RimPower", RimPower.Value);

        asset.SetColor("OutlineColor", OutlineColor.Value);
        // Mat_FlatToonOutline multiplies by view depth out to a metre, screen-space factor up close, metres beyond
        // 0.1 is its ceiling, clamped here cos hint_range binds the editor not code, cheers godot -xlinka
        asset.SetFloat("OutlineWidth", System.Math.Clamp(OutlineWidth.Value, 0f, 0.1f));

        asset.SetTexture("NormalMap", NormalTexture.Asset);
        asset.SetBool("UseNormalMap", NormalTexture.Asset != null);
        asset.SetFloat("NormalScale", NormalStrength.Value);

        asset.SetBool("AlphaClip", UseAlphaCutoff.Value);
        asset.SetFloat("AlphaCutoff", AlphaCutoff.Value);
        asset.SetInt("RenderQueue", RenderQueue.Value);

        // the hook picks the opaque pass for a solid albedo, a texture with alpha of its own keeps blending unless it is
        // clipped, one whose pixels are not read yet counts as having alpha - xlinka
        var albedo = BaseTexture.Asset;
        bool textureAlpha = albedo != null && (albedo.Metadata?.HasAlpha ?? true);
        asset.SetBool("Blended", BaseColor.Value.a < 1f || (textureAlpha && !UseAlphaCutoff.Value));
    }
}
