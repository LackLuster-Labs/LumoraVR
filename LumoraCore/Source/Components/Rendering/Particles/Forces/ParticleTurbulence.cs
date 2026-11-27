// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Modules;

namespace Lumora.Core.Components;

// Three phase-shifted sine octaves, not gradient noise.
[ComponentCategory("Rendering/Particles")]
public sealed class ParticleTurbulence : ParticleModuleBase
{
    public readonly Sync<float> Strength = new();

    // spatial frequency, higher = finer churn
    public readonly Sync<float> Frequency = new();

    // how fast the field scrolls through itself
    public readonly Sync<float> ScrollSpeed = new();

    public override void OnInit()
    {
        base.OnInit();
        Strength.Value = 1f;
        Frequency.Value = 2f;
        ScrollSpeed.Value = 0.6f;
    }

    internal override ParticleSimModule CreateSimModule() => new TurbulentForce();

    internal override void PushParameters(ParticleSimModule module)
    {
        var turbulence = (TurbulentForce)module;
        turbulence.Mode = ParticleForceMode.Additive;
        turbulence.Strength = Strength.Value;
        turbulence.Frequency = Frequency.Value;
        turbulence.ScrollSpeed = ScrollSpeed.Value;
    }
}
