// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Lumora.Simulation.Particles.Emitters;

// Skin only sampled triangle corners using current bones and shape weights, keeping cost proportional to emitted particles. Sampling uses rest-pose triangle areas. - xlinka
public sealed class PosedMeshSurfaceEmitter : ParticleSimEmitter
{
    private readonly List<int> _triangles = new();
    private float[] _areas = System.Array.Empty<float>();
    private float _totalArea;
    private PhosMesh? _cachedMesh;
    private int _cachedTriangleCount = -1;
    private int _cachedVertexCount = -1;

    // rest pose, read only
    public PhosMesh? Mesh;

    // mesh bone index to sim space, bind pose folded in. owner fills [0, BoneCount)
    public float4x4[] Bones = System.Array.Empty<float4x4>();
    public int BoneCount;

    // same bones one pose earlier for SurfaceVelocity, only read while PreviousValid
    public float4x4[] PreviousBones = System.Array.Empty<float4x4>();
    public bool PreviousValid;

    // mesh space to sim space, for vertices with no bone and for LocalSpace directions
    public float4x4 Unbound = float4x4.Identity;
    public float4x4 PreviousUnbound = float4x4.Identity;

    // seconds between the previous pose and this one
    public float PoseInterval = 1f / 60f;

    // active shape frames and weights this pose, [0, ShapeCount)
    public PhosBlendShapeFrame?[] Shapes = System.Array.Empty<PhosBlendShapeFrame?>();
    public float[] ShapeWeights = System.Array.Empty<float>();
    public int ShapeCount;

    public MeshEmissionSource EmitFrom = MeshEmissionSource.Faces;

    public bool UseVertexColors = true;

    public MeshEmitterDirection DirectionMode = MeshEmitterDirection.TangentSpace;

    // LocalSpace = mesh space, TangentSpace = x tangent y bitangent z normal
    public float3 Direction = float3.Forward;

    public bool WeightByArea = true;

    // fraction of the surface's own velocity the particle inherits, 0 ignores it
    public float SurfaceVelocity;

    public float RandomDirectionWeight;

    public override bool InitializesRotations => false;
    public override bool InitializesLifetimes => false;
    public override bool InitializesDirections => true;
    public override bool InitializesColors => UseVertexColors && (Mesh?.HasColors ?? false);
    public override bool InitializesSizes => false;

    public void EnsureBoneCapacity(int count)
    {
        if (Bones.Length < count)
            System.Array.Resize(ref Bones, count);
        if (PreviousBones.Length < count)
            System.Array.Resize(ref PreviousBones, count);
    }

    public void EnsureShapeCapacity(int count)
    {
        if (Shapes.Length < count)
            System.Array.Resize(ref Shapes, count);
        if (ShapeWeights.Length < count)
            System.Array.Resize(ref ShapeWeights, count);
    }

    public override int Emit(int count, Span<float3> positions, Span<floatQ> rotations, Span<float3> directions,
        Span<colorHDR> colors, Span<float3> sizes, Span<float> lifetimes)
    {
        var mesh = Mesh;
        if (mesh == null || mesh.VertexCount == 0 || mesh.RawPositions.Length < mesh.VertexCount)
            return 0;

        int vertexCount = mesh.VertexCount;
        var meshColors = mesh.HasColors && mesh.RawColors.Length >= vertexCount ? mesh.RawColors : null;
        bool writeColors = InitializesColors && meshColors != null;
        var random = Simulation.Random;
        float velocityShare = PreviousValid && PoseInterval > 1e-5f ? SurfaceVelocity : 0f;
        int written = 0;

        if (EmitFrom == MeshEmissionSource.Vertices)
        {
            for (int i = 0; i < count; i++)
            {
                int vertex = random.Range(0, vertexCount);
                Skin(mesh, vertex, Bones, in Unbound, out var p, out var n, out var t);
                positions[written] = p;
                var direction = DirectionAt(n, t);
                if (velocityShare > 0f)
                {
                    Skin(mesh, vertex, PreviousBones, in PreviousUnbound, out var before, out _, out _);
                    direction += (p - before) * (velocityShare / PoseInterval);
                }
                directions[written] = direction;
                if (writeColors)
                    colors[written] = meshColors![vertex];
                written++;
            }
        }
        else
        {
            EnsureTriangleCache(mesh);
            int triangleCount = _triangles.Count / 3;
            if (triangleCount == 0)
                return 0;
            bool byArea = WeightByArea && _totalArea > 0f;

            for (int i = 0; i < count; i++)
            {
                int triangle = (byArea ? PickByArea(random.Value * _totalArea) : random.Range(0, triangleCount)) * 3;
                int a = _triangles[triangle];
                int b = _triangles[triangle + 1];
                int c = _triangles[triangle + 2];
                var bary = EmitFrom == MeshEmissionSource.Edges ? EdgeBarycentric(random) : random.BarycentricCoordinate;

                Skin(mesh, a, Bones, in Unbound, out var pa, out var na, out var ta);
                Skin(mesh, b, Bones, in Unbound, out var pb, out var nb, out var tb);
                Skin(mesh, c, Bones, in Unbound, out var pc, out var nc, out var tc);
                var p = pa * bary.x + pb * bary.y + pc * bary.z;
                positions[written] = p;
                var direction = DirectionAt(na * bary.x + nb * bary.y + nc * bary.z, ta * bary.x + tb * bary.y + tc * bary.z);
                if (velocityShare > 0f)
                {
                    Skin(mesh, a, PreviousBones, in PreviousUnbound, out var qa, out _, out _);
                    Skin(mesh, b, PreviousBones, in PreviousUnbound, out var qb, out _, out _);
                    Skin(mesh, c, PreviousBones, in PreviousUnbound, out var qc, out _, out _);
                    var before = qa * bary.x + qb * bary.y + qc * bary.z;
                    direction += (p - before) * (velocityShare / PoseInterval);
                }
                directions[written] = direction;
                if (writeColors)
                    colors[written] = meshColors![a] * bary.x + meshColors![b] * bary.y + meshColors![c] * bary.z;
                written++;
            }
        }

        DirectionTransformHelper.ApplyRandomSpread(directions.Slice(0, written), random, RandomDirectionWeight);
        return written;
    }

    // one vertex through its shapes then its up to four bones, the order the renderer poses it in
    private void Skin(PhosMesh mesh, int vertex, float4x4[] bones, in float4x4 unbound, out float3 position,
        out float3 normal, out float3 tangent)
    {
        var source = mesh.RawPositions[vertex];
        var sourceNormal = mesh.HasNormals && mesh.RawNormals.Length > vertex ? mesh.RawNormals[vertex] : float3.Up;
        float3 sourceTangent;
        if (mesh.HasTangents && mesh.RawTangents.Length > vertex)
        {
            var t4 = mesh.RawTangents[vertex];
            sourceTangent = new float3(t4.x, t4.y, t4.z);
        }
        else
        {
            sourceTangent = float3.Zero;
        }

        for (int s = 0; s < ShapeCount; s++)
        {
            var frame = Shapes[s];
            if (frame == null)
                continue;
            float weight = ShapeWeights[s];
            source += frame.PositionAt(vertex) * weight;
            if (frame.HasNormals)
                sourceNormal += frame.NormalAt(vertex) * weight;
        }

        position = float3.Zero;
        normal = float3.Zero;
        tangent = float3.Zero;
        float total = 0f;
        var bindings = mesh.HasBoneBindings ? mesh.RawBoneBindings : null;
        if (bindings != null && bindings.Length > vertex && BoneCount > 0)
        {
            var binding = bindings[vertex];
            Add(bones, (int)binding.boneIndices.x, binding.boneWeights.x, source, sourceNormal, sourceTangent,
                ref position, ref normal, ref tangent, ref total);
            Add(bones, (int)binding.boneIndices.y, binding.boneWeights.y, source, sourceNormal, sourceTangent,
                ref position, ref normal, ref tangent, ref total);
            Add(bones, (int)binding.boneIndices.z, binding.boneWeights.z, source, sourceNormal, sourceTangent,
                ref position, ref normal, ref tangent, ref total);
            Add(bones, (int)binding.boneIndices.w, binding.boneWeights.w, source, sourceNormal, sourceTangent,
                ref position, ref normal, ref tangent, ref total);
        }

        if (total <= 0f)
        {
            position = unbound.MultiplyPoint(source);
            normal = unbound.MultiplyVector(sourceNormal);
            tangent = unbound.MultiplyVector(sourceTangent);
            return;
        }
        position /= total;
    }

    private void Add(float4x4[] bones, int bone, float weight, in float3 source, in float3 sourceNormal, in float3 sourceTangent,
        ref float3 position, ref float3 normal, ref float3 tangent, ref float total)
    {
        if (weight <= 0f || bone < 0 || bone >= BoneCount)
            return;
        ref readonly var m = ref bones[bone];
        position += m.MultiplyPoint(source) * weight;
        normal += m.MultiplyVector(sourceNormal) * weight;
        tangent += m.MultiplyVector(sourceTangent) * weight;
        total += weight;
    }

    private float3 DirectionAt(in float3 normal, in float3 tangent)
    {
        if (DirectionMode != MeshEmitterDirection.TangentSpace)
            return Unbound.MultiplyVector(Direction);

        float nlen = normal.Length;
        if (nlen < 1e-6f)
            return Unbound.MultiplyVector(Direction);
        var n = normal / nlen;
        var t = tangent - n * float3.Dot(tangent, n);
        float tlen = t.Length;
        if (tlen < 1e-6f)
        {
            t = float3.Cross(n, MathF.Abs(n.y) < 0.99f ? float3.Up : float3.Right);
            tlen = t.Length;
        }
        t /= tlen;
        var bitangent = float3.Cross(n, t);
        var d = Direction;
        return t * d.x + bitangent * d.y + n * d.z;
    }

    private static float3 EdgeBarycentric(SeededRandom random)
    {
        float t = random.Value;
        return random.Range(0, 3) switch
        {
            0 => new float3(1f - t, t, 0f),
            1 => new float3(0f, 1f - t, t),
            _ => new float3(t, 0f, 1f - t),
        };
    }

    private int PickByArea(float at)
    {
        var areas = _areas;
        int lo = 0;
        int hi = _triangles.Count / 3 - 1;
        while (lo < hi)
        {
            int mid = (lo + hi) >> 1;
            if (areas[mid] < at)
                lo = mid + 1;
            else
                hi = mid;
        }
        return lo;
    }

    // rebuilt when the mesh, vertex count or triangle count changes, never on a pose change
    private void EnsureTriangleCache(PhosMesh mesh)
    {
        int total = 0;
        for (int s = 0; s < mesh.Submeshes.Count; s++)
        {
            if (mesh.Submeshes[s].Topology == PhosTopology.Triangles)
                total += mesh.Submeshes[s].Count;
        }
        if (ReferenceEquals(_cachedMesh, mesh) && _cachedTriangleCount == total && _cachedVertexCount == mesh.VertexCount)
            return;

        _cachedMesh = mesh;
        _cachedTriangleCount = total;
        _cachedVertexCount = mesh.VertexCount;
        _triangles.Clear();
        int vertexCount = mesh.VertexCount;
        for (int s = 0; s < mesh.Submeshes.Count; s++)
        {
            var submesh = mesh.Submeshes[s];
            if (submesh.Topology != PhosTopology.Triangles)
                continue;
            var indices = submesh.RawIndices;
            int indexCount = submesh.IndexCount;
            for (int i = 0; i + 2 < indexCount; i += 3)
            {
                int a = indices[i], b = indices[i + 1], c = indices[i + 2];
                if ((uint)a >= (uint)vertexCount || (uint)b >= (uint)vertexCount || (uint)c >= (uint)vertexCount)
                    continue;
                _triangles.Add(a);
                _triangles.Add(b);
                _triangles.Add(c);
            }
        }

        int triangles = _triangles.Count / 3;
        if (_areas.Length < triangles)
            _areas = new float[triangles];
        var rest = mesh.RawPositions;
        float running = 0f;
        for (int t = 0; t < triangles; t++)
        {
            var pa = rest[_triangles[t * 3]];
            var pb = rest[_triangles[t * 3 + 1]];
            var pc = rest[_triangles[t * 3 + 2]];
            running += float3.Cross(pb - pa, pc - pa).Length * 0.5f;
            _areas[t] = running;
        }
        _totalArea = running;
    }
}
