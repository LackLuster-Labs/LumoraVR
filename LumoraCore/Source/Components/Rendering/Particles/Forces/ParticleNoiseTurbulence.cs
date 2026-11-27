// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;
using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Modules;

namespace Lumora.Core.Components;

// Swirl produces eddies without pooling; Scroll translates the field and Evolution changes it in place. Identical seeds and fixed steps produce matching fields.
[ComponentCategory("Rendering/Particles")]
public sealed class ParticleNoiseTurbulence : ParticleModuleBase
{
    [Quantity(typeof(AccelerationKind))]
    public readonly Sync<float> Strength = new();

    // features per metre, higher = finer churn
    public readonly Sync<float> Frequency = new();

    // detail layers, each 2x finer and half as strong, each costs as much as the first
    [Range(1, 4)]
    public readonly Sync<int> Octaves = new();

    public readonly Sync<bool> Swirl = new();

    // m/s, sim space
    public readonly Sync<float3> Scroll = new();

    // how fast the field morphs in place
    public readonly Sync<float> Evolution = new();

    // added to the system seed so two of these on one system differ
    public readonly Sync<int> Seed = new();

    public readonly Sync<ParticleForceMode> Mode = new();

    public override void OnInit()
    {
        base.OnInit();
        Strength.Value = 1f;
        Frequency.Value = 1f;
        Octaves.Value = 1;
        Swirl.Value = true;
        Scroll.Value = float3.Zero;
        Evolution.Value = 0.3f;
        Seed.Value = 0;
        Mode.Value = ParticleForceMode.Additive;
    }

    internal override ParticleSimModule CreateSimModule() => new NoiseTurbulenceForce();

    internal override void PushParameters(ParticleSimModule module)
    {
        var noise = (NoiseTurbulenceForce)module;
        noise.Strength = Strength.Value;
        noise.Frequency = Frequency.Value;
        noise.Octaves = Octaves.Value;
        noise.Swirl = Swirl.Value;
        noise.Scroll = Scroll.Value;
        noise.Evolution = Evolution.Value;
        noise.Seed = Seed.Value;
        noise.Mode = Mode.Value;
    }
}
