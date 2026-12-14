// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Modules;
using Lumora.Script;

namespace Lumora.Core.Components;

[ComponentCategory("Rendering/Particles")]
public sealed class ParticleOriginForce : ParticleModuleBase
{
    public readonly Sync<float> Force = new();
    public readonly Sync<ForceFalloff> Mode = new();
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> MinDistance = new();
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> MaxDistance = new();

    public override void OnInit()
    {
        base.OnInit();
        Force.Value = 1f;
        Mode.Value = ForceFalloff.Linear;
        MinDistance.Value = 0.01f;
        MaxDistance.Value = float.PositiveInfinity;
    }

    internal override ParticleSimModule CreateSimModule() => new OriginForce();

    internal override void PushParameters(ParticleSimModule module)
    {
        var origin = (OriginForce)module;
        origin.Force = Force.Value;
        origin.Mode = Mode.Value.ToSim();
        origin.MinDistance = MinDistance.Value;
        origin.MaxDistance = MaxDistance.Value;
    }
}
