// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Script;

namespace Lumora.Core.Assets;

public abstract class LitSliceBase : MaterialProvider, ICommonMaterial
{
    public const int MaxSlicers = 8;

    [OldName("TextureScale")]
    public readonly Sync<float2> Tiling;
    [OldName("TextureOffset")]
    public readonly Sync<float2> TilingOffset;

    [OldName("AlbedoColor")]
    public readonly Sync<colorHDR> BaseColor;
    public readonly Sync<colorHDR> EdgeColor;
    [OldName("AlbedoTexture")]
    public readonly AssetRef<TextureAsset> BaseTexture;

    [OldName("EmissiveColor")]
    public readonly Sync<colorHDR> GlowColor;
    [OldName("EdgeEmissiveColor")]
    public readonly Sync<colorHDR> EdgeGlowColor;
    [OldName("EmissiveMap")]
    public readonly AssetRef<TextureAsset> GlowTexture;

    [OldName("NormalMap")]
    public readonly AssetRef<TextureAsset> NormalTexture;
    [OldName("NormalScale")]
    public readonly Sync<float> NormalStrength;

    [OldName("OcclusionMap")]
    public readonly AssetRef<TextureAsset> OcclusionTexture;

    [OldName("DetailTextureScale")]
    public readonly Sync<float2> DetailTiling;
    [OldName("DetailTextureOffset")]
    public readonly Sync<float2> DetailTilingOffset;
    [OldName("DetailAlbedoTexture")]
    public readonly AssetRef<TextureAsset> DetailBaseTexture;
    [OldName("DetailNormalMap")]
    public readonly AssetRef<TextureAsset> DetailNormalTexture;
    [OldName("DetailNormalScale")]
    public readonly Sync<float> DetailNormalStrength;

    public readonly Sync<Culling> Culling;

    [OldName("HideSlicers")]
    public readonly Sync<bool> HidePlanes;
    [OldName("Slicers")]
    public readonly SyncList<SlicePlane> Planes;
    public readonly Sync<bool> LocalSpace;
    [Quantity(typeof(DistanceKind))]
    [OldName("EdgeTransitionStart")]
    public readonly Sync<float> EdgeFadeStart;
    [Quantity(typeof(DistanceKind))]
    [OldName("EdgeTransitionEnd")]
    public readonly Sync<float> EdgeFadeEnd;

    public readonly Sync<AlphaHandling> AlphaHandling;
    [OldName("AlphaClip")]
    public readonly Sync<float> AlphaCutoff;

    // package value only, the shader has no depth bias
    [OldName("OffsetFactor")]
    public readonly Sync<float> DepthOffsetSlope;
    [OldName("OffsetUnits")]
    public readonly Sync<float> DepthOffsetUnits;

    public readonly Sync<int> RenderQueue;

    private static readonly string[] Variants = LitEffectShaders.Paths("Slice");
    private static readonly string[] SlicerNames = { "Slicer0", "Slicer1", "Slicer2", "Slicer3", "Slicer4", "Slicer5", "Slicer6", "Slicer7" };

    protected override MaterialType MaterialType => MaterialType.LitSlice;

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

    protected LitSliceBase()
    {
        Tiling = new Sync<float2>(this, float2.One);
        TilingOffset = new Sync<float2>(this, float2.Zero);

        BaseColor = new Sync<colorHDR>(this, colorHDR.White);
        EdgeColor = new Sync<colorHDR>(this, colorHDR.White);
        BaseTexture = new AssetRef<TextureAsset>(this);

        GlowColor = new Sync<colorHDR>(this, colorHDR.Black);
        EdgeGlowColor = new Sync<colorHDR>(this, colorHDR.Black);
        GlowTexture = new AssetRef<TextureAsset>(this);

        NormalTexture = new AssetRef<TextureAsset>(this);
        NormalStrength = new Sync<float>(this, 1f);

        OcclusionTexture = new AssetRef<TextureAsset>(this);

        DetailTiling = new Sync<float2>(this, float2.One);
        DetailTilingOffset = new Sync<float2>(this, float2.Zero);
        DetailBaseTexture = new AssetRef<TextureAsset>(this);
        DetailNormalTexture = new AssetRef<TextureAsset>(this);
        DetailNormalStrength = new Sync<float>(this, 1f);

        // both sides, a cut-open shell shows its inside
        Culling = new Sync<Culling>(this, Assets.Culling.None);

        HidePlanes = new Sync<bool>(this, false);
        Planes = new SyncList<SlicePlane>();
        LocalSpace = new Sync<bool>(this, false);
        EdgeFadeStart = new Sync<float>(this, 0f);
        EdgeFadeEnd = new Sync<float>(this, 0.01f);

        AlphaHandling = new Sync<AlphaHandling>(this, Assets.AlphaHandling.Opaque);
        AlphaCutoff = new Sync<float>(this, 0f);

        DepthOffsetSlope = new Sync<float>(this, 0f);
        DepthOffsetUnits = new Sync<float>(this, 0f);
        RenderQueue = new Sync<int>(this, -1);

        Planes.ElementsAdded += OnSlicersAdded;
        Planes.ElementsRemoving += OnSlicersRemoving;
        Planes.ElementsRemoved += OnSlicersRemoved;
    }

    // a list raises no change pass on its component, so planes report here
    // same once-a-frame change pass as the material's fields, a driven plane moves every frame
    internal void SlicersChanged() => NotifyChanged();

    private void OnSlicersAdded(SyncElementList<SlicePlane> list, int index, int count)
    {
        for (int i = index; i < index + count && i < list.Count; i++)
        {
            var plane = list[i];
            if (plane != null)
                plane.Owner = this;
        }
        SlicersChanged();
    }

    private void OnSlicersRemoving(SyncElementList<SlicePlane> list, int index, int count)
    {
        for (int i = index; i < index + count && i < list.Count; i++)
        {
            var plane = list[i];
            if (plane != null)
                plane.Owner = null;
        }
    }

    private void OnSlicersRemoved(SyncElementList<SlicePlane> list, int index, int count) => SlicersChanged();

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        var blend = AlphaHandling.Value switch
        {
            Assets.AlphaHandling.AlphaClip => BlendMode.Cutout,
            Assets.AlphaHandling.AlphaBlend => BlendMode.Transparent,
            _ => BlendMode.Opaque
        };
        if (MaterialVariantSource.Effect("Slice", Specular, blend == BlendMode.Transparent, Culling.Value, DepthOffsetSlope.Value != 0f || DepthOffsetUnits.Value != 0f) is { } biased)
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
        asset.SetColor("EdgeColor", EdgeColor.Value);
        asset.SetTexture("AlbedoTexture", BaseTexture.Asset);

        asset.SetColor("EmissiveColor", GlowColor.Value);
        asset.SetColor("EdgeEmissiveColor", EdgeGlowColor.Value);
        asset.SetTexture("EmissiveMap", GlowTexture.Asset);

        asset.SetTexture("NormalMap", NormalTexture.Asset);
        asset.SetFloat("NormalScale", NormalStrength.Value);

        asset.SetTexture("OcclusionMap", OcclusionTexture.Asset);

        asset.SetFloat2("DetailTextureScale", DetailTiling.Value);
        asset.SetFloat2("DetailTextureOffset", DetailTilingOffset.Value);
        asset.SetTexture("DetailAlbedoTexture", DetailBaseTexture.Asset);
        asset.SetTexture("DetailNormalMap", DetailNormalTexture.Asset);
        asset.SetFloat("DetailNormalScale", DetailNormalStrength.Value);

        asset.SetBool("LocalSpace", LocalSpace.Value);
        asset.SetFloat("EdgeTransitionStart", EdgeFadeStart.Value);
        asset.SetFloat("EdgeTransitionEnd", EdgeFadeEnd.Value);

        // unused slots go to zero, the shader reads that as end of list
        int count = HidePlanes.Value ? 0 : System.Math.Min(Planes.Count, MaxSlicers);
        for (int i = 0; i < MaxSlicers; i++)
        {
            var plane = i < count ? Planes[i] : null;
            asset.SetFloat4(SlicerNames[i], plane != null ? plane.Plane : float4.Zero);
        }

        UpdateWorkflow(asset);
    }

    protected abstract void UpdateWorkflow(MaterialAsset asset);
}
