// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Assets;

[ComponentCategory("Assets/Materials/Toon")]
public class ShellFurMaterial : MaterialProvider
{
    [OldName("Color")]
    public readonly Sync<colorHDR> BaseColor;

    // blinn phong, lobe power = Shininess * 128 and Gloss scales it, the default 8 is a pinpoint sheen
    // each strands gloss gets scaled again by the noise under it
    public readonly Sync<colorHDR> SpecularColor;
    [Range(0.01f, 10f, "0.##")]
    public readonly Sync<float> Shininess;
    [Range(0f, 1f, "0.##")]
    public readonly Sync<float> Gloss;

    // silhouette glow, shells only, black = none
    public readonly Sync<colorHDR> RimColor;
    public readonly Sync<float> RimPower;

    // Length is in mesh units so fur scales with the object, Hardness multiplies how far the shells reach
    // Thinness tiles the noise, finer as it rises, Shading darkens inner shells toward the skin and Coloring lets
    // noise tint strands lighter and darker
    [Range(0f, 0.25f, "0.###")]
    [Quantity(typeof(DistanceKind))]
    [OldName("FurLength")]
    public readonly Sync<float> Length;
    [Range(0f, 5f, "0.##")]
    [OldName("FurHardness")]
    public readonly Sync<float> Reach;
    [Range(0f, 5f, "0.##")]
    [OldName("FurThinness")]
    public readonly Sync<float> StrandDensity;
    [Range(0f, 1f, "0.##")]
    [OldName("FurShading")]
    public readonly Sync<float> InnerShade;
    [Range(0f, 1f, "0.##")]
    [OldName("FurColoring")]
    public readonly Sync<float> StrandTint;

    // RGB = colour, ALPHA = length mask, past half the length a shell only grows where alpha reaches its layer
    [OldName("Base")]
    public readonly AssetRef<TextureAsset> BaseTexture;
    // skin normal map, shells keep the mesh normal
    [OldName("NormalMap")]
    public readonly AssetRef<TextureAsset> NormalTexture;
    // red = strands and a texel below AlphaCutoff is a gap, unbound means every shell is solid
    [OldName("Noise")]
    public readonly AssetRef<TextureAsset> StrandTexture;
    [OldName("TextureScale")]
    public readonly Sync<float2> Tiling;
    [OldName("TextureOffset")]
    public readonly Sync<float2> TilingOffset;
    public readonly Sync<float> AlphaCutoff;

    // bends the tips, grows with layer squared
    // Global = world direction like gravity or wind, Local goes through the camera projection and follows the view
    // each component clamped to -1..1
    [OldName("ForceGlobal")]
    public readonly Sync<float4> WorldBend;
    [OldName("ForceLocal")]
    public readonly Sync<float4> ViewBend;

    // -1 = default
    public readonly Sync<int> RenderQueue;

    protected override MaterialType MaterialType => MaterialType.ShellFur;

    public ShellFurMaterial()
    {
        BaseColor = new Sync<colorHDR>(this, colorHDR.White);
        SpecularColor = new Sync<colorHDR>(this, colorHDR.White);
        Shininess = new Sync<float>(this, 8f);
        Gloss = new Sync<float>(this, 1f);
        RimColor = new Sync<colorHDR>(this, colorHDR.Black);
        RimPower = new Sync<float>(this, 4f);

        Length = new Sync<float>(this, 0.05f);
        Reach = new Sync<float>(this, 1f);
        StrandDensity = new Sync<float>(this, 2f);
        InnerShade = new Sync<float>(this, 0.25f);
        StrandTint = new Sync<float>(this, 0.1f);

        BaseTexture = new AssetRef<TextureAsset>(this);
        NormalTexture = new AssetRef<TextureAsset>(this);
        StrandTexture = new AssetRef<TextureAsset>(this);
        Tiling = new Sync<float2>(this, float2.One);
        TilingOffset = new Sync<float2>(this, float2.Zero);
        AlphaCutoff = new Sync<float>(this, 0.2f);

        WorldBend = new Sync<float4>(this, float4.Zero);
        ViewBend = new Sync<float4>(this, float4.Zero);
        RenderQueue = new Sync<int>(this, -1);
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        asset.SetFloat("RenderQueue", RenderQueue.Value);

        asset.SetColor("AlbedoColor", BaseColor.Value);
        asset.SetTexture("AlbedoTexture", BaseTexture.Asset);
        asset.SetFloat2("TextureScale", Tiling.Value);
        asset.SetFloat2("TextureOffset", TilingOffset.Value);

        asset.SetColor("SpecularColor", SpecularColor.Value);
        asset.SetFloat("Shininess", Shininess.Value);
        asset.SetFloat("Gloss", Gloss.Value);
        asset.SetColor("RimColor", RimColor.Value);
        asset.SetFloat("RimPower", RimPower.Value);

        asset.SetFloat("FurLength", Length.Value);
        asset.SetFloat("FurHardness", Reach.Value);
        asset.SetFloat("FurThinness", StrandDensity.Value);
        asset.SetFloat("FurShading", InnerShade.Value);
        asset.SetFloat("FurColoring", StrandTint.Value);

        asset.SetTexture("NormalMap", NormalTexture.Asset);
        asset.SetTexture("NoiseTexture", StrandTexture.Asset);
        asset.SetFloat("AlphaCutoff", AlphaCutoff.Value);

        asset.SetFloat4("ForceGlobal", WorldBend.Value);
        asset.SetFloat4("ForceLocal", ViewBend.Value);
    }

    public override bool PrimaryColorIsTextured => BaseTexture.Target != null;

    public override bool TryGetPrimaryColor(out colorHDR color)
    {
        color = BaseColor.Value;
        return true;
    }
}
