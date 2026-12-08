// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;
using Lumora.Script;

namespace Lumora.Core.Assets;

public abstract class LitProximityBase : MaterialProvider, ICommonMaterial
{
    public const int MaxPoints = 16;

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

    [Quantity(typeof(DistanceKind))]
    [OldName("GridSize")]
    public readonly Sync<float3> SnapGrid;
    [Quantity(typeof(DistanceKind))]
    [OldName("GridOffset")]
    public readonly Sync<float3> SnapGridOffset;

    [Quantity(typeof(DistanceKind))]
    [OldName("DisplaceFrom")]
    public readonly Sync<float> PushStart;
    [Quantity(typeof(DistanceKind))]
    [OldName("DisplaceTo")]
    public readonly Sync<float> PushEnd;
    [Quantity(typeof(DistanceKind))]
    [OldName("DisplaceMagnitudeFrom")]
    public readonly Sync<float> PushAtStart;
    [Quantity(typeof(DistanceKind))]
    [OldName("DisplaceMagnitudeTo")]
    public readonly Sync<float> PushAtEnd;

    [Quantity(typeof(DistanceKind))]
    [OldName("EmissionFrom")]
    public readonly Sync<float> GlowStart;
    [Quantity(typeof(DistanceKind))]
    [OldName("EmissionTo")]
    public readonly Sync<float> GlowEnd;
    [OldName("EmissionColorFrom")]
    public readonly Sync<colorHDR> GlowAtStart;
    [OldName("EmissionColorTo")]
    public readonly Sync<colorHDR> GlowAtEnd;

    [OldName("OverrideDisplacementDirection")]
    public readonly Sync<float3> PushDirection;

    public readonly Sync<bool> LocalSpace;
    public readonly SyncList<ProximityPoint> Points;

    public readonly Sync<Culling> Culling;
    [OldName("Transparent")]
    public readonly Sync<bool> Blended;

    // package value only, the shader has no depth bias
    [OldName("OffsetFactor")]
    public readonly Sync<float> DepthOffsetSlope;
    [OldName("OffsetUnits")]
    public readonly Sync<float> DepthOffsetUnits;

    public readonly Sync<int> RenderQueue;

    private static readonly string[] Variants = LitEffectShaders.Paths("DistanceLerp");
    private static readonly string[] PointNames = Names("Point");
    private static readonly string[] TintNames = Names("PointTint");

    protected override MaterialType MaterialType => MaterialType.LitProximity;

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

    protected LitProximityBase()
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

        SnapGrid = new Sync<float3>(this, float3.Zero);
        SnapGridOffset = new Sync<float3>(this, float3.Zero);

        PushStart = new Sync<float>(this, 1f);
        PushEnd = new Sync<float>(this, 0f);
        PushAtStart = new Sync<float>(this, 0f);
        PushAtEnd = new Sync<float>(this, 0.25f);

        GlowStart = new Sync<float>(this, 1f);
        GlowEnd = new Sync<float>(this, 0f);
        GlowAtStart = new Sync<colorHDR>(this, colorHDR.Transparent);
        GlowAtEnd = new Sync<colorHDR>(this, new colorHDR(1.5f, 1.5f, 1.5f, 0f));

        PushDirection = new Sync<float3>(this, float3.Zero);

        LocalSpace = new Sync<bool>(this, false);
        Points = new SyncList<ProximityPoint>();

        Culling = new Sync<Culling>(this, Assets.Culling.Back);
        Blended = new Sync<bool>(this, false);

        DepthOffsetSlope = new Sync<float>(this, 0f);
        DepthOffsetUnits = new Sync<float>(this, 0f);
        RenderQueue = new Sync<int>(this, -1);

        Points.ElementsAdded += OnPointsAdded;
        Points.ElementsRemoving += OnPointsRemoving;
        Points.ElementsRemoved += OnPointsRemoved;
    }

    private static string[] Names(string prefix)
    {
        var names = new string[MaxPoints];
        for (int i = 0; i < MaxPoints; i++)
            names[i] = prefix + i;
        return names;
    }

    // a list raises no change pass on its component, so points report here
    // same once-a-frame change pass as the material's fields, a driven point moves every frame
    internal void PointsChanged() => NotifyChanged();

    private void OnPointsAdded(SyncElementList<ProximityPoint> list, int index, int count)
    {
        for (int i = index; i < index + count && i < list.Count; i++)
        {
            var point = list[i];
            if (point != null)
                point.Owner = this;
        }
        PointsChanged();
    }

    private void OnPointsRemoving(SyncElementList<ProximityPoint> list, int index, int count)
    {
        for (int i = index; i < index + count && i < list.Count; i++)
        {
            var point = list[i];
            if (point != null)
                point.Owner = null;
        }
    }

    private void OnPointsRemoved(SyncElementList<ProximityPoint> list, int index, int count) => PointsChanged();

    protected override void UpdateMaterial(MaterialAsset asset)
    {
        if (MaterialVariantSource.Effect("DistanceLerp", Specular, Blended.Value, Culling.Value, DepthOffsetSlope.Value != 0f || DepthOffsetUnits.Value != 0f) is { } biased)
            asset.SetCustomShaderSource(biased);
        else
            asset.SetCustomShader(LitEffectShaders.Pick(Variants, Specular, Blended.Value, Culling.Value));
        asset.SetFloat("OffsetFactor", DepthOffsetSlope.Value);
        asset.SetFloat("OffsetUnits", DepthOffsetUnits.Value);
        asset.SetBlendMode(Blended.Value ? BlendMode.Transparent : BlendMode.Opaque);
        asset.SetCulling(Culling.Value);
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

        asset.SetFloat3("GridSize", SnapGrid.Value);
        asset.SetFloat3("GridOffset", SnapGridOffset.Value);

        asset.SetFloat("DisplaceFrom", PushStart.Value);
        asset.SetFloat("DisplaceTo", PushEnd.Value);
        asset.SetFloat("DisplaceMagnitudeFrom", PushAtStart.Value);
        asset.SetFloat("DisplaceMagnitudeTo", PushAtEnd.Value);

        asset.SetFloat("EmissionFrom", GlowStart.Value);
        asset.SetFloat("EmissionTo", GlowEnd.Value);
        asset.SetColor("EmissionColorFrom", GlowAtStart.Value);
        asset.SetColor("EmissionColorTo", GlowAtEnd.Value);

        asset.SetFloat3("OverrideDisplacementDirection", PushDirection.Value);
        asset.SetBool("LocalSpace", LocalSpace.Value);

        int count = System.Math.Min(Points.Count, MaxPoints);
        asset.SetInt("PointCount", count);
        for (int i = 0; i < MaxPoints; i++)
        {
            var point = i < count ? Points[i] : null;
            asset.SetFloat3(PointNames[i], point != null ? point.Position.Value : float3.Zero);
            asset.SetColor(TintNames[i], point != null ? point.Tint.Value : colorHDR.Black);
        }

        UpdateWorkflow(asset);
    }

    protected abstract void UpdateWorkflow(MaterialAsset asset);
}
