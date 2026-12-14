// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Assets;
using Lumora.Core.Math;
using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Emitters;
using SimParticles = Lumora.Simulation.Particles.Emitters;

namespace Lumora.Core.Components;

[ComponentCategory("Rendering/Particles")]
public sealed class MeshEmitter : ParticleEmitterBase
{
    // ProceduralMesh or MeshProvider
    public readonly SyncRef<Component> SourceMesh = new();

    public readonly Sync<MeshEmitSource> EmitFrom = new();

    // multiplies by the mesh vertex colour where there is one
    [OldName("UseVertexColors")]
    public readonly Sync<bool> UseMeshColors = new();

    public readonly Sync<MeshEmitDirection> DirectionMode = new();

    // read in the frame DirectionMode picks
    public readonly Sync<float3> Direction = new();

    // a big triangle gets as many as its size earns, off picks every triangle as often whatever its size
    public readonly Sync<bool> WeightByArea = new();

    public override void OnInit()
    {
        base.OnInit();
        EmitFrom.Value = MeshEmitSource.Faces;
        UseMeshColors.Value = true;
        DirectionMode.Value = MeshEmitDirection.TangentSpace;
        Direction.Value = float3.Forward;
        WeightByArea.Value = true;
    }

    internal override ParticleSimEmitter CreateSimEmitter() => new MeshSurfaceEmitter();

    internal override void PushParameters(ParticleSimEmitter emitter, in float4x4 toSystemSpace)
    {
        var mesh = (MeshSurfaceEmitter)emitter;
        mesh.Transform = toSystemSpace;
        mesh.Mesh = SourceMesh.Target switch
        {
            Meshes.ProceduralMesh procedural => procedural.PhosMesh,
            MeshProvider provider => provider.Asset?.MeshData,
            _ => null
        };
        mesh.EmitFrom = EmitFrom.Value;
        mesh.UseVertexColors = UseMeshColors.Value;
        mesh.DirectionMode = DirectionMode.Value;
        mesh.Direction = Direction.Value;
        mesh.WeightByArea = WeightByArea.Value;
        mesh.DirectionRandomness = DirectionRandomness.Value;
    }
}
