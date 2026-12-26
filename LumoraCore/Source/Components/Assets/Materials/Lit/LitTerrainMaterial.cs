// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Assets;

// LayerTiling = scale in xy, offset in zw, on the first UV
// smoothness = layer albedo alpha times Smoothness - xlinka
[ComponentCategory("Assets/Materials/PBS")]
public class LitTerrainMaterial : MaterialProvider, ICommonMaterial
{
    [Group("Paint")]
    public readonly AssetRef<TextureAsset> ControlMap0;

    [Group("Paint")]
    public readonly AssetRef<TextureAsset> ControlMap1;

    // scale/offset from the mesh's first UV to the control maps, so samples land on texel centres
    [Group("Paint")]
    public readonly Sync<float4> ControlTiling;

    [Group("Layer 0")]
    public readonly AssetRef<TextureAsset> LayerTexture0;

    [Group("Layer 0")]
    public readonly AssetRef<TextureAsset> LayerNormal0;

    [Group("Layer 0")]
    public readonly Sync<colorHDR> LayerTint0;

    [Group("Layer 0")]
    public readonly Sync<float4> LayerTiling0;

    [Group("Layer 0")]
    [Range(0f, 4f, "0.00")]
    public readonly Sync<float> LayerNormalScale0;

    [Group("Layer 0")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> LayerMetallic0;

    [Group("Layer 0")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> LayerSmoothness0;

    [Group("Layer 1")]
    public readonly AssetRef<TextureAsset> LayerTexture1;

    [Group("Layer 1")]
    public readonly AssetRef<TextureAsset> LayerNormal1;

    [Group("Layer 1")]
    public readonly Sync<colorHDR> LayerTint1;

    [Group("Layer 1")]
    public readonly Sync<float4> LayerTiling1;

    [Group("Layer 1")]
    [Range(0f, 4f, "0.00")]
    public readonly Sync<float> LayerNormalScale1;

    [Group("Layer 1")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> LayerMetallic1;

    [Group("Layer 1")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> LayerSmoothness1;

    [Group("Layer 2")]
    public readonly AssetRef<TextureAsset> LayerTexture2;

    [Group("Layer 2")]
    public readonly AssetRef<TextureAsset> LayerNormal2;

    [Group("Layer 2")]
    public readonly Sync<colorHDR> LayerTint2;

    [Group("Layer 2")]
    public readonly Sync<float4> LayerTiling2;

    [Group("Layer 2")]
    [Range(0f, 4f, "0.00")]
    public readonly Sync<float> LayerNormalScale2;

    [Group("Layer 2")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> LayerMetallic2;

    [Group("Layer 2")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> LayerSmoothness2;

    [Group("Layer 3")]
    public readonly AssetRef<TextureAsset> LayerTexture3;

    [Group("Layer 3")]
    public readonly AssetRef<TextureAsset> LayerNormal3;

    [Group("Layer 3")]
    public readonly Sync<colorHDR> LayerTint3;

    [Group("Layer 3")]
    public readonly Sync<float4> LayerTiling3;

    [Group("Layer 3")]
    [Range(0f, 4f, "0.00")]
    public readonly Sync<float> LayerNormalScale3;

    [Group("Layer 3")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> LayerMetallic3;

    [Group("Layer 3")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> LayerSmoothness3;

    [Group("Layer 4")]
    public readonly AssetRef<TextureAsset> LayerTexture4;

    [Group("Layer 4")]
    public readonly AssetRef<TextureAsset> LayerNormal4;

    [Group("Layer 4")]
    public readonly Sync<colorHDR> LayerTint4;

    [Group("Layer 4")]
    public readonly Sync<float4> LayerTiling4;

    [Group("Layer 4")]
    [Range(0f, 4f, "0.00")]
    public readonly Sync<float> LayerNormalScale4;

    [Group("Layer 4")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> LayerMetallic4;

    [Group("Layer 4")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> LayerSmoothness4;

    [Group("Layer 5")]
    public readonly AssetRef<TextureAsset> LayerTexture5;

    [Group("Layer 5")]
    public readonly AssetRef<TextureAsset> LayerNormal5;

    [Group("Layer 5")]
    public readonly Sync<colorHDR> LayerTint5;

    [Group("Layer 5")]
    public readonly Sync<float4> LayerTiling5;

    [Group("Layer 5")]
    [Range(0f, 4f, "0.00")]
    public readonly Sync<float> LayerNormalScale5;

    [Group("Layer 5")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> LayerMetallic5;

    [Group("Layer 5")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> LayerSmoothness5;

    [Group("Layer 6")]
    public readonly AssetRef<TextureAsset> LayerTexture6;

    [Group("Layer 6")]
    public readonly AssetRef<TextureAsset> LayerNormal6;

    [Group("Layer 6")]
    public readonly Sync<colorHDR> LayerTint6;

    [Group("Layer 6")]
    public readonly Sync<float4> LayerTiling6;

    [Group("Layer 6")]
    [Range(0f, 4f, "0.00")]
    public readonly Sync<float> LayerNormalScale6;

    [Group("Layer 6")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> LayerMetallic6;

    [Group("Layer 6")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> LayerSmoothness6;

    [Group("Layer 7")]
    public readonly AssetRef<TextureAsset> LayerTexture7;

    [Group("Layer 7")]
    public readonly AssetRef<TextureAsset> LayerNormal7;

    [Group("Layer 7")]
    public readonly Sync<colorHDR> LayerTint7;

    [Group("Layer 7")]
    public readonly Sync<float4> LayerTiling7;

    [Group("Layer 7")]
    [Range(0f, 4f, "0.00")]
    public readonly Sync<float> LayerNormalScale7;

    [Group("Layer 7")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> LayerMetallic7;

    [Group("Layer 7")]
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> LayerSmoothness7;

    public readonly Sync<int> RenderQueue;

    [Group("Rendering")]
    public readonly Sync<Culling> Culling;

    private string? _source;
    private Culling _sourceCulling;

    protected override MaterialType MaterialType => MaterialType.NamedShader;

    public colorHDR Color
    {
        get => LayerTint0.Value;
        set => LayerTint0.Value = value;
    }

    public IAssetProvider<TextureAsset> MainTexture
    {
        get => LayerTexture0.Target;
        set => LayerTexture0.Target = value;
    }

    public LitTerrainMaterial()
    {
        ControlMap0 = new AssetRef<TextureAsset>(this);
        ControlMap1 = new AssetRef<TextureAsset>(this);
        ControlTiling = new Sync<float4>(this, new float4(1f, 1f, 0f, 0f));
        RenderQueue = new Sync<int>(this, -1);
        Culling = new Sync<Culling>(this, Assets.Culling.Back);

        LayerTexture0 = new AssetRef<TextureAsset>(this);
        LayerNormal0 = new AssetRef<TextureAsset>(this);
        LayerTint0 = new Sync<colorHDR>(this, colorHDR.White);
        LayerTiling0 = new Sync<float4>(this, new float4(1f, 1f, 0f, 0f));
        LayerNormalScale0 = new Sync<float>(this, 1f);
        LayerMetallic0 = new Sync<float>(this, 0f);
        LayerSmoothness0 = new Sync<float>(this, 0f);

        LayerTexture1 = new AssetRef<TextureAsset>(this);
        LayerNormal1 = new AssetRef<TextureAsset>(this);
        LayerTint1 = new Sync<colorHDR>(this, colorHDR.White);
        LayerTiling1 = new Sync<float4>(this, new float4(1f, 1f, 0f, 0f));
        LayerNormalScale1 = new Sync<float>(this, 1f);
        LayerMetallic1 = new Sync<float>(this, 0f);
        LayerSmoothness1 = new Sync<float>(this, 0f);

        LayerTexture2 = new AssetRef<TextureAsset>(this);
        LayerNormal2 = new AssetRef<TextureAsset>(this);
        LayerTint2 = new Sync<colorHDR>(this, colorHDR.White);
        LayerTiling2 = new Sync<float4>(this, new float4(1f, 1f, 0f, 0f));
        LayerNormalScale2 = new Sync<float>(this, 1f);
        LayerMetallic2 = new Sync<float>(this, 0f);
        LayerSmoothness2 = new Sync<float>(this, 0f);

        LayerTexture3 = new AssetRef<TextureAsset>(this);
        LayerNormal3 = new AssetRef<TextureAsset>(this);
        LayerTint3 = new Sync<colorHDR>(this, colorHDR.White);
        LayerTiling3 = new Sync<float4>(this, new float4(1f, 1f, 0f, 0f));
        LayerNormalScale3 = new Sync<float>(this, 1f);
        LayerMetallic3 = new Sync<float>(this, 0f);
        LayerSmoothness3 = new Sync<float>(this, 0f);

        LayerTexture4 = new AssetRef<TextureAsset>(this);
        LayerNormal4 = new AssetRef<TextureAsset>(this);
        LayerTint4 = new Sync<colorHDR>(this, colorHDR.White);
        LayerTiling4 = new Sync<float4>(this, new float4(1f, 1f, 0f, 0f));
        LayerNormalScale4 = new Sync<float>(this, 1f);
        LayerMetallic4 = new Sync<float>(this, 0f);
        LayerSmoothness4 = new Sync<float>(this, 0f);

        LayerTexture5 = new AssetRef<TextureAsset>(this);
        LayerNormal5 = new AssetRef<TextureAsset>(this);
        LayerTint5 = new Sync<colorHDR>(this, colorHDR.White);
        LayerTiling5 = new Sync<float4>(this, new float4(1f, 1f, 0f, 0f));
        LayerNormalScale5 = new Sync<float>(this, 1f);
        LayerMetallic5 = new Sync<float>(this, 0f);
        LayerSmoothness5 = new Sync<float>(this, 0f);

        LayerTexture6 = new AssetRef<TextureAsset>(this);
        LayerNormal6 = new AssetRef<TextureAsset>(this);
        LayerTint6 = new Sync<colorHDR>(this, colorHDR.White);
        LayerTiling6 = new Sync<float4>(this, new float4(1f, 1f, 0f, 0f));
        LayerNormalScale6 = new Sync<float>(this, 1f);
        LayerMetallic6 = new Sync<float>(this, 0f);
        LayerSmoothness6 = new Sync<float>(this, 0f);

        LayerTexture7 = new AssetRef<TextureAsset>(this);
        LayerNormal7 = new AssetRef<TextureAsset>(this);
        LayerTint7 = new Sync<colorHDR>(this, colorHDR.White);
        LayerTiling7 = new Sync<float4>(this, new float4(1f, 1f, 0f, 0f));
        LayerNormalScale7 = new Sync<float>(this, 1f);
        LayerMetallic7 = new Sync<float>(this, 0f);
        LayerSmoothness7 = new Sync<float>(this, 0f);
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        if (_source == null || _sourceCulling != Culling.Value)
        {
            _sourceCulling = Culling.Value;
            _source = LitSurfaceSource.Build(new LitSurfaceVariant("PBS_Terrain_Core", false, BlendMode.Opaque, ZWrite.Auto, ZTest.LessOrEqual,
                _sourceCulling, false, LitSurfaceFeatures.None));
        }
        asset.SetCustomShaderSource(_source);
        asset.SetCulling(Culling.Value);
        asset.SetFloat("RenderQueue", RenderQueue.Value);
        asset.SetTexture("ControlMap0", ControlMap0.Asset);
        asset.SetTexture("ControlMap1", ControlMap1.Asset);
        asset.SetFloat4("ControlTiling", ControlTiling.Value);

        asset.SetTexture("LayerTexture0", LayerTexture0.Asset);
        asset.SetTexture("LayerNormal0", LayerNormal0.Asset);
        asset.SetColor("LayerTint0", LayerTint0.Value);
        asset.SetFloat4("LayerTiling0", LayerTiling0.Value);
        asset.SetFloat("LayerNormalScale0", LayerNormalScale0.Value);
        asset.SetFloat("LayerMetallic0", LayerMetallic0.Value);
        asset.SetFloat("LayerSmoothness0", LayerSmoothness0.Value);

        asset.SetTexture("LayerTexture1", LayerTexture1.Asset);
        asset.SetTexture("LayerNormal1", LayerNormal1.Asset);
        asset.SetColor("LayerTint1", LayerTint1.Value);
        asset.SetFloat4("LayerTiling1", LayerTiling1.Value);
        asset.SetFloat("LayerNormalScale1", LayerNormalScale1.Value);
        asset.SetFloat("LayerMetallic1", LayerMetallic1.Value);
        asset.SetFloat("LayerSmoothness1", LayerSmoothness1.Value);

        asset.SetTexture("LayerTexture2", LayerTexture2.Asset);
        asset.SetTexture("LayerNormal2", LayerNormal2.Asset);
        asset.SetColor("LayerTint2", LayerTint2.Value);
        asset.SetFloat4("LayerTiling2", LayerTiling2.Value);
        asset.SetFloat("LayerNormalScale2", LayerNormalScale2.Value);
        asset.SetFloat("LayerMetallic2", LayerMetallic2.Value);
        asset.SetFloat("LayerSmoothness2", LayerSmoothness2.Value);

        asset.SetTexture("LayerTexture3", LayerTexture3.Asset);
        asset.SetTexture("LayerNormal3", LayerNormal3.Asset);
        asset.SetColor("LayerTint3", LayerTint3.Value);
        asset.SetFloat4("LayerTiling3", LayerTiling3.Value);
        asset.SetFloat("LayerNormalScale3", LayerNormalScale3.Value);
        asset.SetFloat("LayerMetallic3", LayerMetallic3.Value);
        asset.SetFloat("LayerSmoothness3", LayerSmoothness3.Value);

        asset.SetTexture("LayerTexture4", LayerTexture4.Asset);
        asset.SetTexture("LayerNormal4", LayerNormal4.Asset);
        asset.SetColor("LayerTint4", LayerTint4.Value);
        asset.SetFloat4("LayerTiling4", LayerTiling4.Value);
        asset.SetFloat("LayerNormalScale4", LayerNormalScale4.Value);
        asset.SetFloat("LayerMetallic4", LayerMetallic4.Value);
        asset.SetFloat("LayerSmoothness4", LayerSmoothness4.Value);

        asset.SetTexture("LayerTexture5", LayerTexture5.Asset);
        asset.SetTexture("LayerNormal5", LayerNormal5.Asset);
        asset.SetColor("LayerTint5", LayerTint5.Value);
        asset.SetFloat4("LayerTiling5", LayerTiling5.Value);
        asset.SetFloat("LayerNormalScale5", LayerNormalScale5.Value);
        asset.SetFloat("LayerMetallic5", LayerMetallic5.Value);
        asset.SetFloat("LayerSmoothness5", LayerSmoothness5.Value);

        asset.SetTexture("LayerTexture6", LayerTexture6.Asset);
        asset.SetTexture("LayerNormal6", LayerNormal6.Asset);
        asset.SetColor("LayerTint6", LayerTint6.Value);
        asset.SetFloat4("LayerTiling6", LayerTiling6.Value);
        asset.SetFloat("LayerNormalScale6", LayerNormalScale6.Value);
        asset.SetFloat("LayerMetallic6", LayerMetallic6.Value);
        asset.SetFloat("LayerSmoothness6", LayerSmoothness6.Value);

        asset.SetTexture("LayerTexture7", LayerTexture7.Asset);
        asset.SetTexture("LayerNormal7", LayerNormal7.Asset);
        asset.SetColor("LayerTint7", LayerTint7.Value);
        asset.SetFloat4("LayerTiling7", LayerTiling7.Value);
        asset.SetFloat("LayerNormalScale7", LayerNormalScale7.Value);
        asset.SetFloat("LayerMetallic7", LayerMetallic7.Value);
        asset.SetFloat("LayerSmoothness7", LayerSmoothness7.Value);
    }
}
