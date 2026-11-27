// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Modules;
using Lumora.Script;

namespace Lumora.Core.Components;

[ComponentCategory("Rendering/Particles")]
public sealed class ParticleLights : ParticleModuleBase
{
    [Group("Budget")]
    // hard cap on published candidates
    public readonly Sync<int> MaxLights = new();

    public readonly Sync<ParticleLightSelection> Selection = new();

    // EveryNth stride, 1 = every particle
    public readonly Sync<int> Stride = new();

    [Group("Light")]
    public readonly Sync<colorHDR> BaseColor = new();
    public readonly Sync<float> BaseIntensity = new();

    // metres
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> BaseRange = new();

    [Group("From Particle")]
    public readonly Sync<bool> ColorFromParticle = new();

    // particle alpha scales intensity so the light fades with its particle
    public readonly Sync<bool> IntensityFromAlpha = new();

    public readonly Sync<bool> RangeFromSize = new();
    public readonly Sync<ParticleSizeAxis> RangeAxis = new();

    [Group("Rank")]
    // share of the lifetime the rank rises over after birth
    [Quantity(typeof(RatioKind))]
    public readonly Sync<float> RiseFraction = new();

    // share it falls over before death
    [Quantity(typeof(RatioKind))]
    public readonly Sync<float> FallFraction = new();

    // Spot = a cone per particle, not omni
    [Group("Spot")]
    public readonly Sync<ParticleLightKind> Kind = new();

    public readonly Sync<ParticleLightAim> Aim = new();

    // Fixed aim, and a still particle's aim under Velocity. sim space
    public readonly Sync<float3> Direction = new();

    // Facing aim, particle-local axis the cone opens along
    public readonly Sync<float3> Axis = new();

    // degrees, cone centre to edge
    [Range(1f, 89f, "F0")]
    public readonly Sync<float> SpotAngle = new();

    public override void OnInit()
    {
        base.OnInit();
        MaxLights.Value = 8;
        Selection.Value = ParticleLightSelection.EveryNth;
        Stride.Value = 8;
        BaseColor.Value = colorHDR.White;
        BaseIntensity.Value = 1f;
        BaseRange.Value = 4f;
        ColorFromParticle.Value = true;
        IntensityFromAlpha.Value = true;
        RangeFromSize.Value = true;
        RangeAxis.Value = ParticleSizeAxis.Average;
        RiseFraction.Value = 0.1f;
        FallFraction.Value = 0.25f;
        Kind.Value = ParticleLightKind.Point;
        Aim.Value = ParticleLightAim.Velocity;
        Direction.Value = float3.Down;
        Axis.Value = float3.Forward;
        SpotAngle.Value = 30f;
    }

    internal override ParticleSimModule CreateSimModule() => new ParticleLightsModule();

    internal override void PushParameters(ParticleSimModule module)
    {
        var lights = (ParticleLightsModule)module;
        lights.MaxLights = MaxLights.Value;
        lights.Selection = Selection.Value;
        lights.Stride = Stride.Value;
        lights.BaseColor = BaseColor.Value;
        lights.BaseIntensity = BaseIntensity.Value;
        lights.BaseRange = BaseRange.Value;
        lights.ColorFromParticle = ColorFromParticle.Value;
        lights.IntensityFromAlpha = IntensityFromAlpha.Value;
        lights.RangeFromSize = RangeFromSize.Value;
        lights.RangeAxis = RangeAxis.Value;
        lights.RiseFraction = RiseFraction.Value;
        lights.FallFraction = FallFraction.Value;
        lights.Kind = Kind.Value;
        lights.Aim = Aim.Value;
        lights.Direction = Direction.Value;
        lights.Axis = Axis.Value;
        lights.SpotAngle = SpotAngle.Value;
    }
}
