// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Assets;

public abstract class LitDisplaceBase : MaterialProvider, ICommonMaterial
{
    [OldName("TextureScale")]
    public readonly Sync<float2> Tiling;
    [OldName("TextureOffset")]
    public readonly Sync<float2> TilingOffset;

    [OldName("AlbedoColor")]
    public readonly Sync<colorHDR> BaseColor;
    [OldName("AlbedoTexture")]
    public readonly AssetRef<TextureAsset> BaseTexture;

    [OldName("EmissiveColor")]
    public readonly Sync<colorHDR> GlowColor;
    [OldName("EmissiveMap")]
    public readonly AssetRef<TextureAsset> GlowTexture;

    [OldName("NormalMap")]
    public readonly AssetRef<TextureAsset> NormalTexture;
    [OldName("NormalScale")]
    public readonly Sync<float> NormalStrength;

    [OldName("OcclusionMap")]
    public readonly AssetRef<TextureAsset> OcclusionTexture;

    [OldName("VertexDisplaceMap")]
    public readonly AssetRef<TextureAsset> DisplaceTexture;
    [Quantity(typeof(DistanceKind))]
    [OldName("VertexDisplaceMagnitude")]
    public readonly Sync<float> DisplaceStrength;
    [Quantity(typeof(DistanceKind))]
    [OldName("VertexDisplaceBias")]
    public readonly Sync<float> DisplaceBias;
    [OldName("VertexDisplaceMapScale")]
    public readonly Sync<float2> DisplaceTiling;
    [OldName("VertexDisplaceMapOffset")]
    public readonly Sync<float2> DisplaceTilingOffset;

    [OldName("UVDisplaceMap")]
    public readonly AssetRef<TextureAsset> UVWarpTexture;
    [OldName("UVDisplaceMagnitude")]
    public readonly Sync<float> UVWarpStrength;
    [OldName("UVDisplaceBias")]
    public readonly Sync<float> UVWarpBias;
    [OldName("UVDisplaceMapScale")]
    public readonly Sync<float2> UVWarpTiling;
    [OldName("UVDisplaceMapOffset")]
    public readonly Sync<float2> UVWarpTilingOffset;

    [OldName("WorldspaceVertexOffsetMap")]
    public readonly AssetRef<TextureAsset> WorldOffsetTexture;
    [OldName("WorldspaceOffsetMagnitude")]
    public readonly Sync<float2> WorldOffsetStrength;
    [OldName("WorldspaceVertexOffsetMapScale")]
    public readonly Sync<float2> WorldOffsetTiling;
    [OldName("WorldspaceVertexOffsetMapOffset")]
    public readonly Sync<float2> WorldOffsetTilingOffset;
    [OldName("WorldspaceOffsetPerVertex")]
    public readonly Sync<bool> WorldOffsetPerVertex;

    public readonly Sync<Culling> Culling;
    public readonly Sync<AlphaHandling> AlphaHandling;
    [OldName("AlphaClip")]
    public readonly Sync<float> AlphaCutoff;

    // package value only, the shader has no depth bias
    [OldName("OffsetFactor")]
    public readonly Sync<float> DepthOffsetSlope;
    [OldName("OffsetUnits")]
    public readonly Sync<float> DepthOffsetUnits;

    public readonly Sync<int> RenderQueue;

    private static readonly string[] Variants = LitEffectShaders.Paths("Displace");

    protected override MaterialType MaterialType => MaterialType.LitDisplace;

    protected abstract bool Specular { get; }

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

    protected LitDisplaceBase()
    {
        Tiling = new Sync<float2>(this, float2.One);
        TilingOffset = new Sync<float2>(this, float2.Zero);

        BaseColor = new Sync<colorHDR>(this, colorHDR.White);
        BaseTexture = new AssetRef<TextureAsset>(this);

        GlowColor = new Sync<colorHDR>(this, colorHDR.Black);
        GlowTexture = new AssetRef<TextureAsset>(this);

        NormalTexture = new AssetRef<TextureAsset>(this);
        NormalStrength = new Sync<float>(this, 1f);

        OcclusionTexture = new AssetRef<TextureAsset>(this);

        DisplaceTexture = new AssetRef<TextureAsset>(this);
        DisplaceStrength = new Sync<float>(this, 1f);
        DisplaceBias = new Sync<float>(this, 0f);
        DisplaceTiling = new Sync<float2>(this, float2.One);
        DisplaceTilingOffset = new Sync<float2>(this, float2.Zero);

        UVWarpTexture = new AssetRef<TextureAsset>(this);
        UVWarpStrength = new Sync<float>(this, 1f);
        UVWarpBias = new Sync<float>(this, 0f);
        UVWarpTiling = new Sync<float2>(this, float2.One);
        UVWarpTilingOffset = new Sync<float2>(this, float2.Zero);

        WorldOffsetTexture = new AssetRef<TextureAsset>(this);
        WorldOffsetStrength = new Sync<float2>(this, float2.One);
        WorldOffsetTiling = new Sync<float2>(this, float2.One);
        WorldOffsetTilingOffset = new Sync<float2>(this, float2.Zero);
        WorldOffsetPerVertex = new Sync<bool>(this, false);

        Culling = new Sync<Culling>(this, Assets.Culling.Back);
        AlphaHandling = new Sync<AlphaHandling>(this, Assets.AlphaHandling.Opaque);
        AlphaCutoff = new Sync<float>(this, 0f);

        DepthOffsetSlope = new Sync<float>(this, 0f);
        DepthOffsetUnits = new Sync<float>(this, 0f);
        RenderQueue = new Sync<int>(this, -1);
    }

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        var blend = AlphaHandling.Value switch
        {
            Assets.AlphaHandling.AlphaClip => BlendMode.Cutout,
            Assets.AlphaHandling.AlphaBlend => BlendMode.Transparent,
            _ => BlendMode.Opaque
        };
        if (MaterialVariantSource.Effect("Displace", Specular, blend == BlendMode.Transparent, Culling.Value, DepthOffsetSlope.Value != 0f || DepthOffsetUnits.Value != 0f) is { } biased)
            asset.SetCustomShaderSource(biased);
        else
            asset.SetCustomShader(LitEffectShaders.Pick(Variants, Specular, blend == BlendMode.Transparent, Culling.Value));
        asset.SetFloat("OffsetFactor", DepthOffsetSlope.Value);
        asset.SetFloat("OffsetUnits", DepthOffsetUnits.Value);
        asset.SetBlendMode(blend);
        asset.SetCulling(Culling.Value);
        asset.SetFloat("AlphaClip", AlphaCutoff.Value);
        asset.SetFloat("RenderQueue", RenderQueue.Value);

        asset.SetFloat2("TextureScale", Tiling.Value);
        asset.SetFloat2("TextureOffset", TilingOffset.Value);

        asset.SetColor("AlbedoColor", BaseColor.Value);
        asset.SetTexture("AlbedoTexture", BaseTexture.Asset);

        asset.SetColor("EmissiveColor", GlowColor.Value);
        asset.SetTexture("EmissiveMap", GlowTexture.Asset);

        asset.SetTexture("NormalMap", NormalTexture.Asset);
        asset.SetFloat("NormalScale", NormalStrength.Value);

        asset.SetTexture("OcclusionMap", OcclusionTexture.Asset);

        asset.SetTexture("VertexDisplaceMap", DisplaceTexture.Asset);
        asset.SetFloat("VertexDisplaceMagnitude", DisplaceStrength.Value);
        asset.SetFloat("VertexDisplaceBias", DisplaceBias.Value);
        asset.SetFloat2("VertexDisplaceMapScale", DisplaceTiling.Value);
        asset.SetFloat2("VertexDisplaceMapOffset", DisplaceTilingOffset.Value);

        // "Uv" not the members "UV", snake case turns the property into the uniform name and two capitals split into u_v, ffs
        asset.SetTexture("UvDisplaceMap", UVWarpTexture.Asset);
        asset.SetFloat("UvDisplaceMagnitude", UVWarpStrength.Value);
        asset.SetFloat("UvDisplaceBias", UVWarpBias.Value);
        asset.SetFloat2("UvDisplaceMapScale", UVWarpTiling.Value);
        asset.SetFloat2("UvDisplaceMapOffset", UVWarpTilingOffset.Value);

        asset.SetTexture("WorldspaceVertexOffsetMap", WorldOffsetTexture.Asset);
        asset.SetFloat2("WorldspaceOffsetMagnitude", WorldOffsetStrength.Value);
        asset.SetFloat2("WorldspaceVertexOffsetMapScale", WorldOffsetTiling.Value);
        asset.SetFloat2("WorldspaceVertexOffsetMapOffset", WorldOffsetTilingOffset.Value);
        asset.SetBool("WorldspaceOffsetPerVertex", WorldOffsetPerVertex.Value);

        UpdateWorkflow(asset);
    }

    protected abstract void UpdateWorkflow(MaterialAsset asset);
}
