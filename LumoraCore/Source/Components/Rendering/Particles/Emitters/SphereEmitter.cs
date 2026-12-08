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

    [OldName("DirectionReferencePoint")]
    public readonly Sync<float3> OutwardBias = new();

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

    internal override ParticleSimEmitter CreateSimEmitter() => new SimParticles.SphereShape();

    internal override void PushParameters(ParticleSimEmitter emitter, in float4x4 toSystemSpace)
    {
        var sphere = (SimParticles.SphereShape)emitter;
        sphere.Transform = toSystemSpace;
        sphere.Radius = Radius.Value;
        sphere.EmitFromShell = FromShell.Value;
        sphere.DirectionMode = DirectionMode.Value.ToSim();
        sphere.FixedDirection = Direction.Value;
        sphere.DirectionScale = DirectionScaling.Value.ToSim();
        sphere.OutwardBias = OutwardBias.Value;
        sphere.DirectionRandomness = DirectionRandomness.Value;
    }
}
