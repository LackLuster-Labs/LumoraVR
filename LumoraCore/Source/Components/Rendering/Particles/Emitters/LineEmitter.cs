// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;
using Lumora.Core.Math;
using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Emitters;
using SimParticles = Lumora.Simulation.Particles.Emitters;

namespace Lumora.Core.Components;

// colour and direction set per end, interpolated along the segment
[ComponentCategory("Rendering/Particles")]
public sealed class LineEmitter : ParticleEmitterBase
{
    [OldName("Point0")]
    public readonly Sync<float3> StartPoint = new();
    [OldName("Point1")]
    public readonly Sync<float3> EndPoint = new();
    [OldName("Color0")]
    public readonly Sync<colorHDR> StartColor = new();
    [OldName("Color1")]
    public readonly Sync<colorHDR> EndColor = new();
    public readonly Sync<LineEmitDirection> DirectionMode = new();
    [OldName("Direction0")]
    public readonly Sync<float3> StartDirection = new();
    [OldName("Direction1")]
    public readonly Sync<float3> EndDirection = new();

    // FollowLine only, which way up the directions turn round the line
    public readonly Sync<float3> AlignedUp = new();

    public override void OnInit()
    {
        base.OnInit();
        StartPoint.Value = float3.Left;
        EndPoint.Value = float3.Right;
        StartColor.Value = colorHDR.White;
        EndColor.Value = colorHDR.White;
        StartDirection.Value = float3.Up;
        EndDirection.Value = float3.Up;
        AlignedUp.Value = float3.Up;
    }

    internal override ParticleSimEmitter CreateSimEmitter() => new SimParticles.LineShape();

    internal override void PushParameters(ParticleSimEmitter emitter, in float4x4 toSystemSpace)
    {
        var line = (SimParticles.LineShape)emitter;
        line.Transform = toSystemSpace;
        line.StartPoint = StartPoint.Value;
        line.EndPoint = EndPoint.Value;
        line.StartColor = StartColor.Value;
        line.EndColor = EndColor.Value;
        line.DirectionMode = DirectionMode.Value.ToSim();
        line.StartDirection = StartDirection.Value;
        line.EndDirection = EndDirection.Value;
        line.UpDirection = AlignedUp.Value;
        line.DirectionRandomness = DirectionRandomness.Value;
    }
}
