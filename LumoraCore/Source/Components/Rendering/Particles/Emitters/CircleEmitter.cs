// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;
using Lumora.Core.Math;
using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Emitters;
using Lumora.Script;
using SimParticles = Lumora.Simulation.Particles.Emitters;

namespace Lumora.Core.Components;

[ComponentCategory("Rendering/Particles")]
public sealed class CircleEmitter : ParticleEmitterBase
{
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Radius = new();

    // per-axis disc scale, for ellipses
    public readonly Sync<float2> Scale = new();

    // rim only, not the whole disc
    public readonly Sync<bool> FromShell = new();

    // plane of the disc, slot-local
    public readonly Sync<CircleEmitterAlignment> Alignment = new();

    public readonly Sync<CircleEmitterDirection> DirectionMode = new();

    // Fixed modes only, slot-local
    public readonly Sync<float3> Direction = new();

    public readonly Sync<EmitterDirectionScaling> DirectionScaling = new();

    public override void OnInit()
    {
        base.OnInit();
        Radius.Value = 1f;
        Scale.Value = float2.One;
        Alignment.Value = CircleEmitterAlignment.XZ;
        DirectionMode.Value = CircleEmitterDirection.RadialUniform;
        Direction.Value = float3.Up;
        DirectionScaling.Value = EmitterDirectionScaling.Unit;
    }

    internal override ParticleSimEmitter CreateSimEmitter() => new SimParticles.CircleEmitter();

    internal override void PushParameters(ParticleSimEmitter emitter, in float4x4 toSystemSpace)
    {
        var circle = (SimParticles.CircleEmitter)emitter;
        circle.Transform = toSystemSpace;
        circle.Radius = Radius.Value;
        circle.Scale = Scale.Value;
        circle.EmitFromShell = FromShell.Value;
        circle.Alignment = Alignment.Value;
        circle.DirectionMode = DirectionMode.Value;
        circle.Direction = Direction.Value;
        circle.DirectionTransformMode = DirectionScaling.Value.ToSim();
        circle.RandomDirectionWeight = RandomDirectionWeight.Value;
    }
}
