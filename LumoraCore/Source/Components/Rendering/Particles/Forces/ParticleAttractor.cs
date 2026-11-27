// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Modules;
using Lumora.Script;

namespace Lumora.Core.Components;

// negative Strength pushes
[ComponentCategory("Rendering/Particles")]
public sealed class ParticleAttractor : ParticleModuleBase
{
    [Quantity(typeof(AccelerationKind))]
    public readonly Sync<float> Strength = new();

    // force hits zero at this distance, 0 = constant pull
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Range = new();

    public override void OnInit()
    {
        base.OnInit();
        Strength.Value = 4f;
        Range.Value = 0f;
    }

    internal override ParticleSimModule CreateSimModule() => new AttractorForce();

    internal override void PushParameters(ParticleSimModule module)
    {
        var attractor = (AttractorForce)module;
        // attractor is on its own slot, resolve its position into sim space every frame
        var target = System.Target;
        attractor.Center = target != null ? target.WorldPointToSimulation(Slot.GlobalPosition) : float3.Zero;
        attractor.Strength = Strength.Value;
        attractor.Range = Range.Value;
    }
}
