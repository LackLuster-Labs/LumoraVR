// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Modules;
using Lumora.Script;

namespace Lumora.Core.Components;

// inverse-square modes need the distance clamps or near the centre the impulse goes unbounded
[ComponentCategory("Rendering/Particles")]
public sealed class ParticleRadialForce : ParticleModuleBase
{
    public readonly Sync<float> Force = new();
    public readonly Sync<RadialForceMode> Mode = new();

    // falloff stops growing below this distance
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> MinDistance = new();

    // falloff stops shrinking above this distance
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> MaxDistance = new();

    public override void OnInit()
    {
        base.OnInit();
        Force.Value = 1f;
        Mode.Value = RadialForceMode.InverseSquared;
        MinDistance.Value = 0.05f;
        MaxDistance.Value = float.PositiveInfinity;
    }

    internal override ParticleSimModule CreateSimModule() => new RadialForce();

    internal override void PushParameters(ParticleSimModule module)
    {
        var radial = (RadialForce)module;
        var target = System.Target;
        radial.Center = target != null ? target.WorldPointToSimulation(Slot.GlobalPosition) : float3.Zero;
        radial.Force = Force.Value;
        radial.Mode = Mode.Value;
        radial.MinDistance = MinDistance.Value;
        radial.MaxDistance = MaxDistance.Value;
    }
}
