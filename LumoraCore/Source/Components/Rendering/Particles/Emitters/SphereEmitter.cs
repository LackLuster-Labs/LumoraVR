// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Emitters;
using Lumora.Script;
using SimParticles = Lumora.Simulation.Particles.Emitters;

namespace Lumora.Core.Components;

// volume or shell, radially outward
[ComponentCategory("Rendering/Particles")]
public sealed class SphereEmitter : ParticleEmitterBase
{
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Radius = new();

    // surface only, not the full volume
    public readonly Sync<bool> FromShell = new();

    public readonly Sync<float3> DirectionReferencePoint = new();

    public readonly Sync<SphereEmitDirection> DirectionMode = new();

    // Fixed mode only
    public readonly Sync<float3> Direction = new();

    // Fixed mode only
    public readonly Sync<EmitterDirectionScaling> DirectionScaling = new();

    public override void OnInit()
    {
        base.OnInit();
        Radius.Value = 0.5f;
        DirectionMode.Value = SphereEmitDirection.Outward;
        Direction.Value = float3.Up;
        DirectionScaling.Value = EmitterDirectionScaling.Unit;
    }

    internal override ParticleSimEmitter CreateSimEmitter() => new SimParticles.SphereEmitter();

    internal override void PushParameters(ParticleSimEmitter emitter, in float4x4 toSystemSpace)
    {
        var sphere = (SimParticles.SphereEmitter)emitter;
        sphere.Transform = toSystemSpace;
        sphere.Radius = Radius.Value;
        sphere.EmitFromShell = FromShell.Value;
        sphere.DirectionMode = DirectionMode.Value.ToSim();
        sphere.ForcedDirection = Direction.Value;
        sphere.DirectionTransformMode = DirectionScaling.Value.ToSim();
        sphere.DirectionReferencePoint = DirectionReferencePoint.Value;
        sphere.RandomDirectionWeight = RandomDirectionWeight.Value;
    }
}
