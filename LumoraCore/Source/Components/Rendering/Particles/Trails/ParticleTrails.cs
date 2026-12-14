// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;
using Lumora.Core.Math;
using Lumora.Core.Persistence;
using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Modules;
using Lumora.Script;

namespace Lumora.Core.Components;

// changing MaxTrails or MaxPointsPerTrail resets every live trail, theyre setup values so dont bloody drive them -xlinka
[ComponentCategory("Rendering/Particles")]
public sealed class ParticleTrails : ParticleModuleBase
{
    [Group("Capacity")]
    // live trails at once, particles past it get none
    public readonly Sync<int> MaxTrails = new();

    // points per trail, oldest drops past it
    public readonly Sync<int> MaxPointsPerTrail = new();

    // share of particles that get a trail, 0..1
    [Quantity(typeof(RatioKind))]
    public readonly Sync<float> Ratio = new();

    public readonly Sync<StrandDistribution> Distribution = new();

    [Group("Shape")]
    // metres of travel before another point commits
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> MinVertexDistance = new();

    // seconds a point lives
    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> MaxPointAge = new();

    // world diameter multiplier on every point
    public readonly Sync<float> WidthScale = new();

    // smoothed vertices per control segment, 1 = raw polyline
    public readonly Sync<int> Smoothing = new();

    [Group("Death")]
    // cut the trail the moment its particle dies
    public readonly Sync<bool> DieWithParticle = new();

    // seconds for an orphaned trail to fade, 0 = age out on MaxPointAge
    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> DeathFadeTime = new();

    [Group("Inheritance")]
    public readonly Sync<TrailInheritance> ColorInheritance = new();
    public readonly Sync<TrailInheritance> WidthInheritance = new();

    // size axis used as trail width
    public readonly Sync<ParticleSizeAxis> WidthAxis = new();

    public readonly Sync<colorHDR> ColorScale = new();

    [Group("Over Trail")]
    // keys 0 at the particle end to 1 at the oldest end
    public readonly SyncFieldList<float> WidthTimes = new();
    public readonly SyncFieldList<float> WidthValues = new();

    public readonly SyncFieldList<float> ColorTimes = new();
    public readonly SyncFieldList<colorHDR> ColorValues = new();

    [Group("Rendering")]
    public readonly Sync<StrandUVMode> UVMode = new();

    // world length of one texture repeat under TilePerSegment
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> TileLength = new();

    public readonly Sync<StrandAlignment> Alignment = new();

    // up axis for VelocityAligned, sim space
    public readonly Sync<float3> AlignmentUp = new();

    // replaces the built-in strand shader, strand colour still comes in through vertex colours
    public readonly AssetRef<MaterialAsset> Material = new();

    // trail mesh normals and tangents. lit materials need these to shade at all,
    // the built-in shader and unlit read neither, so off by default
    [OldName("GenerateLightingData")]
    public readonly Sync<bool> BuildNormals = new();

    // lay the trails in world space even when the systems Space is System, move the system and what it already drew
    // stays in the air
    // off keeps them in the systems space like everything else -xlinka
    public readonly Sync<bool> RecordInWorld = new();

    // trail width and colour follow what the particle draws at, StartSize and StartColor included
    // off = the old saves rule, the particles starting size and colour, so they look the same
    // on an unsized particle that width is the 1 m placeholder -xlinka
    public readonly Sync<bool> TrailsFollowDrawnLook = new();

    private readonly FloatCurve _widthCurve = new();
    private readonly ColorGradient _colorGradient = new();
    private int _widthRevision = -1;
    private int _colorRevision = -1;

    public override void OnInit()
    {
        base.OnInit();
        MaxTrails.Value = 256;
        MaxPointsPerTrail.Value = 48;
        Ratio.Value = 1f;
        MinVertexDistance.Value = 0.02f;
        MaxPointAge.Value = 0.6f;
        WidthScale.Value = 1f;
        Smoothing.Value = 4;
        DeathFadeTime.Value = 0.25f;
        ColorInheritance.Value = TrailInheritance.Continuous;
        WidthInheritance.Value = TrailInheritance.Birth;
        WidthAxis.Value = ParticleSizeAxis.Average;
        ColorScale.Value = colorHDR.White;
        TileLength.Value = 1f;
        AlignmentUp.Value = float3.Up;
        TrailsFollowDrawnLook.Value = true;
    }

    // OnInit runs before a load too, so a save from before the member existed keeps the old width and colour rule
    public override void Load(DataTreeNode node, LoadControl control)
    {
        base.Load(node, control);
        if (!TrailsFollowDrawnLook.ValueCameFromData)
            TrailsFollowDrawnLook.Value = false;
    }

    internal override ParticleSimModule CreateSimModule() => new TrailSim();

    internal override void PushParameters(ParticleSimModule module)
    {
        var trails = (TrailSim)module;
        trails.MaxTrails = MaxTrails.Value;
        trails.MaxPointsPerTrail = MaxPointsPerTrail.Value;
        trails.Ratio = Ratio.Value;
        trails.Distribution = Distribution.Value;
        trails.MinVertexDistance = MinVertexDistance.Value;
        trails.MaxPointAge = MaxPointAge.Value;
        trails.WidthScale = WidthScale.Value;
        trails.Smoothing = Smoothing.Value;
        trails.DieWithParticle = DieWithParticle.Value;
        trails.DeathFadeTime = DeathFadeTime.Value;
        trails.ColorInheritance = ColorInheritance.Value;
        trails.WidthInheritance = WidthInheritance.Value;
        trails.WidthAxis = WidthAxis.Value;
        trails.ColorScale = ColorScale.Value;
        trails.UVMode = UVMode.Value;
        trails.TileLength = TileLength.Value;
        trails.Alignment = Alignment.Value;
        trails.AlignmentUp = AlignmentUp.Value;
        trails.RecordInWorld = RecordInWorld.Value;
        trails.FollowDrawnLook = TrailsFollowDrawnLook.Value;

        ParticleCurveHelper.Rebuild(WidthTimes, WidthValues, _widthCurve, ref _widthRevision);
        ParticleCurveHelper.RebuildGradient(ColorTimes, ColorValues, _colorGradient, ref _colorRevision);
        trails.WidthOverTrail = _widthCurve;
        trails.ColorOverTrail = _colorGradient;
    }
}
