// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;
using Lumora.Core.Math;
using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Emitters;
using Lumora.Script;
using SimParticles = Lumora.Simulation.Particles.Emitters;

namespace Lumora.Core.Components;

// particles start anywhere in the cone or on its side. for a nozzle spray from a small disc use ConeEmitter
[ComponentCategory("Rendering/Particles")]
public sealed class ConeVolumeEmitter : ParticleEmitterBase
{
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> BaseRadius = new();
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Height = new();
    public readonly Sync<bool> FromShell = new();
    public readonly Sync<ConeEmitterDirection> DirectionMode = new();

    // Fixed mode only, slot-local
    public readonly Sync<float3> Direction = new();

    public readonly Sync<EmitterDirectionScaling> DirectionScaling = new();

    public override void OnInit()
    {
        base.OnInit();
        BaseRadius.Value = 0.5f;
        Height.Value = 1f;
        DirectionMode.Value = ConeEmitterDirection.RadialUniform;
        Direction.Value = float3.Up;
        DirectionScaling.Value = EmitterDirectionScaling.Unit;
    }

    internal override ParticleSimEmitter CreateSimEmitter() => new SimParticles.ConeEmitter();

    internal override void PushParameters(ParticleSimEmitter emitter, in float4x4 toSystemSpace)
    {
        var cone = (SimParticles.ConeEmitter)emitter;
        cone.Transform = toSystemSpace;
        cone.BaseRadius = BaseRadius.Value;
        cone.Height = Height.Value;
        cone.EmitFromShell = FromShell.Value;
        cone.DirectionMode = DirectionMode.Value;
        cone.Direction = Direction.Value;
        cone.DirectionTransformMode = DirectionScaling.Value.ToSim();
        cone.RandomDirectionWeight = RandomDirectionWeight.Value;
    }
}
