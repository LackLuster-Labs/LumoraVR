// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Emitters;
using Lumora.Script;
using SimParticles = Lumora.Simulation.Particles.Emitters;

namespace Lumora.Core.Components;

// box volume or surface, emits along the slot's up axis
[ComponentCategory("Rendering/Particles")]
public sealed class BoxEmitter : ParticleEmitterBase
{
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> Size = new();

    // surface only, not the full volume
    public readonly Sync<bool> FromShell = new();

    // aim out along the nearest face normal, not the slot's up axis
    public readonly Sync<bool> FaceNormalDirection = new();

    // without FaceNormalDirection, slot-local
    public readonly Sync<float3> Direction = new();

    public readonly Sync<EmitterDirectionScaling> DirectionScaling = new();

    public override void OnInit()
    {
        base.OnInit();
        Size.Value = new float3(1f, 0.1f, 1f);
        Direction.Value = float3.Up;
        DirectionScaling.Value = EmitterDirectionScaling.Unit;
    }

    internal override ParticleSimEmitter CreateSimEmitter() => new SimParticles.BoxEmitter();

    internal override void PushParameters(ParticleSimEmitter emitter, in float4x4 toSystemSpace)
    {
        var box = (SimParticles.BoxEmitter)emitter;
        box.Transform = toSystemSpace;
        box.Size = Size.Value;
        box.EmitFromShell = FromShell.Value;
        box.DirectionMode = FaceNormalDirection.Value
            ? BoxEmitterDirection.ClosestFaceNormal
            : BoxEmitterDirection.Fixed;
        box.Direction = Direction.Value;
        box.DirectionTransformMode = DirectionScaling.Value.ToSim();
        box.RandomDirectionWeight = RandomDirectionWeight.Value;
    }
}
