// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Modules;
using Lumora.Script;

namespace Lumora.Core.Components;

// below MinimumVelocity a particle keeps its orientation so one coming to rest doesn't snap around on residual noise
[ComponentCategory("Rendering/Particles")]
public sealed class ParticleOrientByVelocity : ParticleModuleBase
{
    // up axis, sim space
    public readonly Sync<float3> Up = new();

    [Quantity(typeof(SpeedKind))]
    public readonly Sync<float> MinimumVelocity = new();

    // speed band above the minimum where alignment fades in, 0 snaps
    [Quantity(typeof(SpeedKind))]
    [OldName("VelocityTransitionRange")]
    public readonly Sync<float> SpeedFadeRange = new();

    internal override bool RequiresRotationSimulation => true;

    public override void OnInit()
    {
        base.OnInit();
        Up.Value = float3.Up;
    }

    internal override ParticleSimModule CreateSimModule() => new FaceVelocity();

    internal override void PushParameters(ParticleSimModule module)
    {
        var orient = (FaceVelocity)module;
        orient.Up = Up.Value;
        orient.MinimumVelocity = MinimumVelocity.Value;
        orient.SpeedFadeRange = SpeedFadeRange.Value;
    }
}
