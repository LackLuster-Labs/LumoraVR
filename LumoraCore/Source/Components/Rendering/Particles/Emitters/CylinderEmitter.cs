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
    [OldName("ExcludeCaps")]
    public readonly Sync<bool> SideOnly = new();

    public readonly Sync<CylinderEmitDirection> DirectionMode = new();
    [OldName("CapsDirectionMode")]
    public readonly Sync<CylinderCapDirection> CapDirection = new();

    // Fixed modes only, slot-local
    public readonly Sync<float3> Direction = new();

    public readonly Sync<EmitterDirectionScaling> DirectionScaling = new();

    public override void OnInit()
    {
        base.OnInit();
        Radius.Value = 0.5f;
        Height.Value = 1f;
        DirectionMode.Value = CylinderEmitDirection.FromAxis;
        CapDirection.Value = CylinderCapDirection.Facing;
        Direction.Value = float3.Up;
        DirectionScaling.Value = EmitterDirectionScaling.Unit;
    }

    internal override ParticleSimEmitter CreateSimEmitter() => new SimParticles.CylinderShape();

    internal override void PushParameters(ParticleSimEmitter emitter, in float4x4 toSystemSpace)
    {
        var cylinder = (SimParticles.CylinderShape)emitter;
        cylinder.Transform = toSystemSpace;
        cylinder.Radius = Radius.Value;
        cylinder.Height = Height.Value;
        cylinder.EmitFromShell = FromShell.Value;
        cylinder.SideOnly = SideOnly.Value;
        cylinder.DirectionMode = DirectionMode.Value.ToSim();
        cylinder.CapMode = CapDirection.Value.ToSim();
        cylinder.Direction = Direction.Value;
        cylinder.DirectionScale = DirectionScaling.Value.ToSim();
        cylinder.DirectionRandomness = DirectionRandomness.Value;
    }
}
