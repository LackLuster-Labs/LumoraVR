// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Assets;
using Lumora.Core.Math;
using Lumora.Core.Phos;
using Lumora.Simulation.Particles;
using Lumora.Simulation.Particles.Emitters;

namespace Lumora.Core.Components;

// Skins only emitting triangles. Bone bindings use the renderer list, falling back to skeleton names.
[ComponentCategory("Rendering/Particles")]
public sealed class PosedMeshEmitter : ParticleEmitterBase
{
    public readonly SyncRef<SkinnedMeshRenderer> Source = new();

    public readonly Sync<MeshEmissionSource> EmitFrom = new();

    // multiplies by the mesh vertex colour where there is one
    public readonly Sync<bool> UseVertexColors = new();

    public readonly Sync<MeshEmitterDirection> DirectionMode = new();

    // LocalSpace = mesh space. TangentSpace = x along the surface tangent, y across it, z out of it
    public readonly Sync<float3> Direction = new();

    // big triangles emit more so coverage is even however the mesh is cut up
    public readonly Sync<bool> WeightByArea = new();

    // follow shape weights like faces and visemes too, not just bones
    public readonly Sync<bool> FollowShapes = new();

    // share of the surface velocity a particle inherits, 1 flicks off a swinging arm at the arm's speed
    [Range(0f, 1f, "F2", soft: true)]
    public readonly Sync<float> SurfaceVelocity = new();

    private SkinnedMeshRenderer? _mappedRenderer;
    private PhosMesh? _mappedMesh;
    private SkeletonBuilder? _mappedSkeleton;
    private int _mappedBones = -1;
    private int _mappedNames = -1;
    private int _mappedSkeletonBones = -1;
    private Slot?[] _boneSlots = Array.Empty<Slot?>();
    private double _lastPoseTime = double.NaN;

    public override void OnInit()
    {
        base.OnInit();
        EmitFrom.Value = MeshEmissionSource.Faces;
        UseVertexColors.Value = false;
        DirectionMode.Value = MeshEmitterDirection.TangentSpace;
        Direction.Value = new float3(0f, 0f, 0.2f);
        WeightByArea.Value = true;
        FollowShapes.Value = true;
        SurfaceVelocity.Value = 0f;
    }

    internal override ParticleSimEmitter CreateSimEmitter() => new PosedMeshSurfaceEmitter();

    internal override void PushParameters(ParticleSimEmitter emitter, in float4x4 toSystemSpace)
    {
        var posed = (PosedMeshSurfaceEmitter)emitter;
        posed.EmitFrom = EmitFrom.Value;
        posed.UseVertexColors = UseVertexColors.Value;
        posed.DirectionMode = DirectionMode.Value;
        posed.Direction = Direction.Value;
        posed.WeightByArea = WeightByArea.Value;
        posed.SurfaceVelocity = SurfaceVelocity.Value;
        posed.RandomDirectionWeight = RandomDirectionWeight.Value;

        var renderer = Source.Target;
        var mesh = renderer != null && !renderer.IsDestroyed ? renderer.MeshAsset.Asset?.MeshData : null;
        var rendererSlot = renderer?.Slot;
        if (mesh == null || rendererSlot == null || mesh.VertexCount == 0)
        {
            posed.Mesh = null;
            posed.BoneCount = 0;
            posed.ShapeCount = 0;
            posed.PreviousValid = false;
            _lastPoseTime = double.NaN;
            return;
        }

        bool remapped = EnsureBoneMap(renderer!, mesh);
        bool sameMesh = ReferenceEquals(posed.Mesh, mesh) && !remapped;
        posed.Mesh = mesh;

        // bones live in world space. the simulations own inverse not this slots, so a hidden emitter scaled to 0 still works
        var worldToSimulation = posed.Simulation.WorldToSimulation;
        var unbound = worldToSimulation * rendererSlot.LocalToWorld;

        int bones = mesh.BoneCount;
        posed.EnsureBoneCapacity(bones);
        (posed.Bones, posed.PreviousBones) = (posed.PreviousBones, posed.Bones);
        posed.PreviousUnbound = posed.Unbound;
        for (int b = 0; b < bones; b++)
        {
            var bone = _boneSlots[b];
            posed.Bones[b] = bone != null && !bone.IsDestroyed
                ? worldToSimulation * bone.LocalToWorld * mesh.GetBoneBindPose(b)
                : unbound;
        }
        posed.BoneCount = bones;
        posed.Unbound = unbound;

        double now = World?.Time.TotalTime ?? 0d;
        double interval = now - _lastPoseTime;
        posed.PreviousValid = sameMesh && interval > 1e-4 && interval < 0.25;
        posed.PoseInterval = posed.PreviousValid ? (float)interval : 1f / 60f;
        _lastPoseTime = now;

        PushShapes(posed, renderer!, mesh);
    }

    private void PushShapes(PosedMeshSurfaceEmitter posed, SkinnedMeshRenderer renderer, PhosMesh mesh)
    {
        int count = 0;
        if (FollowShapes.Value)
        {
            int shapes = mesh.BlendShapes.Count;
            posed.EnsureShapeCapacity(shapes);
            for (int s = 0; s < shapes; s++)
            {
                if (s >= renderer.BlendShapeWeights.Count)
                    break;
                float weight = renderer.GetEffectiveBlendShapeWeight(s);
                var frames = mesh.BlendShapes[s].Frames;
                if (weight == 0f || frames.Length == 0 || !float.IsFinite(weight))
                    continue;
                posed.Shapes[count] = frames[0];
                posed.ShapeWeights[count] = weight;
                count++;
            }
        }
        for (int s = count; s < posed.ShapeCount; s++)
            posed.Shapes[s] = null;
        posed.ShapeCount = count;
    }

    // true when the map was rebuilt, so a pose from before it is no good for surface velocity
    private bool EnsureBoneMap(SkinnedMeshRenderer renderer, PhosMesh mesh)
    {
        var skeleton = renderer.Skeleton.Target;
        int skeletonBones = skeleton?.BoneSlots.Count ?? -1;
        bool stale = !ReferenceEquals(_mappedRenderer, renderer) || !ReferenceEquals(_mappedMesh, mesh)
            || !ReferenceEquals(_mappedSkeleton, skeleton) || _mappedBones != renderer.Bones.Count
            || _mappedNames != renderer.BoneNames.Count || _mappedSkeletonBones != skeletonBones
            || _boneSlots.Length != mesh.BoneCount;
        if (!stale)
        {
            for (int b = 0; b < _boneSlots.Length; b++)
            {
                if (_boneSlots[b] is { IsDestroyed: true })
                {
                    stale = true;
                    break;
                }
            }
        }
        if (!stale)
            return false;

        _mappedRenderer = renderer;
        _mappedMesh = mesh;
        _mappedSkeleton = skeleton;
        _mappedBones = renderer.Bones.Count;
        _mappedNames = renderer.BoneNames.Count;
        _mappedSkeletonBones = skeletonBones;

        int count = mesh.BoneCount;
        if (_boneSlots.Length != count)
            _boneSlots = new Slot?[count];

        BoneNameMatcher? matcher = null;
        if (skeleton != null && !skeleton.IsDestroyed)
        {
            matcher = new BoneNameMatcher();
            for (int i = 0; i < skeleton.BoneNames.Count && i < skeleton.BoneSlots.Count; i++)
                matcher.Add(skeleton.BoneNames[i], i);
        }

        for (int b = 0; b < count; b++)
        {
            Slot? found = b < renderer.Bones.Count ? renderer.Bones[b] : null;
            if ((found == null || found.IsDestroyed) && matcher != null)
            {
                string? name = b < renderer.BoneNames.Count ? renderer.BoneNames[b] : mesh.GetBoneName(b);
                if (matcher.TryResolve(name, out int index, out _) && index < skeleton!.BoneSlots.Count)
                    found = skeleton.BoneSlots[index];
                else if (b < skeleton!.BoneSlots.Count && renderer.BoneNames.Count == 0 && string.IsNullOrEmpty(mesh.GetBoneName(b)))
                    found = skeleton.BoneSlots[b];
            }
            _boneSlots[b] = found is { IsDestroyed: false } ? found : null;
        }
        return true;
    }
}
