// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Modules;
using Lumora.Script;

namespace Lumora.Core.Components;

[ComponentCategory("Rendering/Particles")]
public sealed class ParticleSizeSine : ParticleModuleBase
{
    // cycles per second, per axis
    [Quantity(typeof(FrequencyKind))]
    public readonly Sync<float3> Frequency = new();

    // radians, per axis
    [Quantity(typeof(AngleKind), "°")]
    public readonly Sync<float3> PhaseOffset = new();

    public readonly Sync<float3> MinMultiplier = new();
    public readonly Sync<float3> MaxMultiplier = new();

    public readonly Sync<bool> SeedPhase = new();

    public override void OnInit()
    {
        base.OnInit();
        Frequency.Value = float3.One;
        MinMultiplier.Value = new float3(0.9f, 0.9f, 0.9f);
        MaxMultiplier.Value = new float3(1.1f, 1.1f, 1.1f);
        SeedPhase.Value = true;
    }

    internal override ParticleSimModule CreateSimModule() => new SizeSineMultiplier();

    internal override void PushParameters(ParticleSimModule module)
    {
        var sine = (SizeSineMultiplier)module;
        sine.Frequency = Frequency.Value;
        sine.PhaseOffset = PhaseOffset.Value;
        sine.MinMultiplier = MinMultiplier.Value;
        sine.MaxMultiplier = MaxMultiplier.Value;
        sine.SeedPhase = SeedPhase.Value;
    }
}
