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
public sealed class CylinderEmitter : ParticleEmitterBase
{
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Radius = new();
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Height = new();
    public readonly Sync<bool> FromShell = new();

    // shell emission only, side wall without the flat ends
    public readonly Sync<bool> ExcludeCaps = new();

    public readonly Sync<CylinderEmitterDirection> DirectionMode = new();
    public readonly Sync<CylinderEmitterCapsDirection> CapsDirectionMode = new();

    // Fixed modes only, slot-local
    public readonly Sync<float3> Direction = new();

    public readonly Sync<EmitterDirectionScaling> DirectionScaling = new();

    public override void OnInit()
    {
        base.OnInit();
        Radius.Value = 0.5f;
        Height.Value = 1f;
        DirectionMode.Value = CylinderEmitterDirection.CircleUniform;
        CapsDirectionMode.Value = CylinderEmitterCapsDirection.Facing;
        Direction.Value = float3.Up;
        DirectionScaling.Value = EmitterDirectionScaling.Unit;
    }

    internal override ParticleSimEmitter CreateSimEmitter() => new SimParticles.CylinderEmitter();

    internal override void PushParameters(ParticleSimEmitter emitter, in float4x4 toSystemSpace)
    {
        var cylinder = (SimParticles.CylinderEmitter)emitter;
        cylinder.Transform = toSystemSpace;
        cylinder.Radius = Radius.Value;
        cylinder.Height = Height.Value;
        cylinder.EmitFromShell = FromShell.Value;
        cylinder.ExcludeCaps = ExcludeCaps.Value;
        cylinder.DirectionMode = DirectionMode.Value;
        cylinder.CapsDirectionMode = CapsDirectionMode.Value;
        cylinder.Direction = Direction.Value;
        cylinder.DirectionTransformMode = DirectionScaling.Value.ToSim();
        cylinder.RandomDirectionWeight = RandomDirectionWeight.Value;
    }
}
