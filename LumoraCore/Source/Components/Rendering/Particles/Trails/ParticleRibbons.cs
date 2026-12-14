// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;
using Lumora.Core.Math;
using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Modules;
using Lumora.Script;

namespace Lumora.Core.Components;

[ComponentCategory("Rendering/Particles")]
public sealed class ParticleRibbons : ParticleModuleBase
{
    [Group("Capacity")]
    // past this the OLDEST ribbons drop
    public readonly Sync<int> MaxRibbons = new();

    // particles per ribbon, reaching it cuts the ribbon
    public readonly Sync<int> MaxRibbonLength = new();

    // share of particles that join a ribbon, 0..1
    [Quantity(typeof(RatioKind))]
    public readonly Sync<float> Ratio = new();

    public readonly Sync<StrandDistribution> Distribution = new();

    [Group("Appearance")]
    [OldName("UseParticleColor")]
    public readonly Sync<bool> FollowParticleColor = new();
    [OldName("UseParticleSize")]
    public readonly Sync<bool> FollowParticleSize = new();
    public readonly Sync<ParticleSizeAxis> WidthAxis = new();
    public readonly Sync<float> WidthScale = new();
    public readonly Sync<colorHDR> ColorScale = new();

    // smoothed vertices per control segment, 1 = raw polyline through the particles
    public readonly Sync<int> Smoothing = new();

    [Group("Over Ribbon")]
    // keys 0 at the newest particle to 1 at the oldest
    public readonly SyncFieldList<float> WidthTimes = new();
    public readonly SyncFieldList<float> WidthValues = new();

    public readonly SyncFieldList<float> ColorTimes = new();
    public readonly SyncFieldList<colorHDR> ColorValues = new();

    [Group("Rendering")]
    public readonly Sync<StrandUVMode> UVMode = new();
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> TileLength = new();
    public readonly Sync<StrandAlignment> Alignment = new();
    public readonly Sync<float3> AlignmentUp = new();

    // same pair as ParticleTrails, ribbon material and the normals a lit one needs
    public readonly AssetRef<MaterialAsset> Material = new();
    [OldName("GenerateLightingData")]
    public readonly Sync<bool> BuildNormals = new();

    // particles dealt round-robin into this many ribbons side by side, so one stream reads as several interleaved
    // bands. 0 and 1 are both the single ribbon every save before this had -xlinka
    public readonly Sync<int> Lanes = new();

    private readonly FloatCurve _widthCurve = new();
    private readonly ColorGradient _colorGradient = new();
    private int _widthRevision = -1;
    private int _colorRevision = -1;

    public override void OnInit()
    {
        base.OnInit();
        MaxRibbons.Value = 64;
        MaxRibbonLength.Value = 64;
        Ratio.Value = 1f;
        FollowParticleColor.Value = true;
        FollowParticleSize.Value = true;
        WidthAxis.Value = ParticleSizeAxis.Average;
        WidthScale.Value = 1f;
        ColorScale.Value = colorHDR.White;
        Smoothing.Value = 4;
        TileLength.Value = 1f;
        AlignmentUp.Value = float3.Up;
        Lanes.Value = 1;
    }

    internal override ParticleSimModule CreateSimModule() => new RibbonSim();

    internal override void PushParameters(ParticleSimModule module)
    {
        var ribbons = (RibbonSim)module;
        ribbons.MaxRibbons = MaxRibbons.Value;
        ribbons.MaxRibbonLength = MaxRibbonLength.Value;
        ribbons.Ratio = Ratio.Value;
        ribbons.Distribution = Distribution.Value;
        ribbons.FollowParticleColor = FollowParticleColor.Value;
        ribbons.FollowParticleSize = FollowParticleSize.Value;
        ribbons.WidthAxis = WidthAxis.Value;
        ribbons.WidthScale = WidthScale.Value;
        ribbons.ColorScale = ColorScale.Value;
        ribbons.Smoothing = Smoothing.Value;
        ribbons.UVMode = UVMode.Value;
        ribbons.TileLength = TileLength.Value;
        ribbons.Alignment = Alignment.Value;
        ribbons.AlignmentUp = AlignmentUp.Value;
        ribbons.Lanes = Lanes.Value;

        ParticleCurveHelper.Rebuild(WidthTimes, WidthValues, _widthCurve, ref _widthRevision);
        ParticleCurveHelper.RebuildGradient(ColorTimes, ColorValues, _colorGradient, ref _colorRevision);
        ribbons.WidthOverRibbon = _widthCurve;
        ribbons.ColorOverRibbon = _colorGradient;
    }
}
