// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Lumora.Simulation.Particles.Emitters;

// triangles picked by area so a dense bit of mesh gets no more than its share. the area table is built with the
// triangle list, a mesh moving its vertices in place keeps the table it had -xlinka
public sealed class MeshSurfaceEmitter : TransformableSimEmitter
{
    private readonly List<int> _triangles = new();
    private float[] _areas = Array.Empty<float>();
    private float _totalArea;
    private PhosMesh? _cachedMesh;
    private int _cachedTriangleCount = -1;
    private int _cachedVertexCount = -1;

    // read only, never modified
    public PhosMesh? Mesh;

    public MeshEmissionSource EmitFrom = MeshEmissionSource.Faces;

    // multiplies the emitted colour by vertex colour where the mesh has it
    public bool UseVertexColors = true;

    public MeshEmitterDirection DirectionMode = MeshEmitterDirection.TangentSpace;

    // read in the frame DirectionMode picks
    public float3 Direction = float3.Forward;

    public bool WeightByArea = true;

    public float RandomDirectionWeight;

    public override bool InitializesRotations => false;
    public override bool InitializesLifetimes => false;
    public override bool InitializesDirections => true;
    public override bool InitializesColors => UseVertexColors && (Mesh?.HasColors ?? false);
    public override bool InitializesSizes => false;

    public override int Emit(int count, Span<float3> positions, Span<floatQ> rotations, Span<float3> directions,
        Span<colorHDR> colors, Span<float3> sizes, Span<float> lifetimes)
    {
        var mesh = Mesh;
        if (mesh == null || mesh.VertexCount == 0)
            return 0;

        var meshPositions = mesh.RawPositions;
        var meshColors = mesh.HasColors ? mesh.RawColors : null;
        bool writeColors = InitializesColors && meshColors != null;

        // tangent space needs normals and tangents, falls back to local space without them
        var mode = DirectionMode;
        if (mode == MeshEmitterDirection.TangentSpace && (!mesh.HasNormals || !mesh.HasTangents))
            mode = MeshEmitterDirection.LocalSpace;
        var meshNormals = mode == MeshEmitterDirection.TangentSpace ? mesh.RawNormals : null;
        var meshTangents = mode == MeshEmitterDirection.TangentSpace ? mesh.RawTangents : null;

        var localDirection = DirectionTransformHelper.Transform(
            in Transform, in Direction, DirectionTransformMode.AsVector);

        var random = Simulation.Random;
        int written = 0;

        if (EmitFrom == MeshEmissionSource.Vertices)
        {
            for (int i = 0; i < count; i++)
            {
                int vertex = random.Range(0, mesh.VertexCount);
                positions[written] = TransformPoint(meshPositions[vertex]);
                directions[written] = mode == MeshEmitterDirection.TangentSpace
                    ? TangentDirection(meshNormals![vertex], meshTangents![vertex])
                    : localDirection;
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

                // edge emission collapses the barycentric onto one triangle edge
                var bary = EmitFrom == MeshEmissionSource.Edges
                    ? EdgeBarycentric(random)
                    : random.BarycentricCoordinate;

                var point = meshPositions[a] * bary.x + meshPositions[b] * bary.y + meshPositions[c] * bary.z;
                positions[written] = TransformPoint(point);

                if (mode == MeshEmitterDirection.TangentSpace)
                {
                    var normal = meshNormals![a] * bary.x + meshNormals![b] * bary.y + meshNormals![c] * bary.z;
                    var tangent = meshTangents![a] * bary.x + meshTangents![b] * bary.y + meshTangents![c] * bary.z;
                    directions[written] = TangentDirection(normal, tangent);
                }
                else
                {
                    directions[written] = localDirection;
                }

                if (writeColors)
                {
                    colors[written] = meshColors![a] * bary.x + meshColors![b] * bary.y + meshColors![c] * bary.z;
                }
                written++;
            }
        }

        DirectionTransformHelper.ApplyRandomSpread(directions.Slice(0, written), random, RandomDirectionWeight);
        return written;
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

    private float3 TangentDirection(in float3 normal, in float4 tangent)
    {
        var n = normal.Normalized;
        var t = new float3(tangent.x, tangent.y, tangent.z);
        float tlen = t.Length;
        if (tlen < 1e-6f)
            return TransformVector(n * Direction.z);
        t /= tlen;
        var bitangent = float3.Cross(n, t) * (tangent.w >= 0f ? 1f : -1f);
        var local = t * Direction.x + bitangent * Direction.y + n * Direction.z;
        return TransformVector(local);
    }

    // first triangle whose running area passes at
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

    // every triangle submesh in one index list plus running areas. rebuilt when the mesh, its vertex or triangle
    // count changes, moving vertices keeps the cache. a triangle pointing past the vertices is left out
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
        var positions = mesh.RawPositions;
        float running = 0f;
        for (int t = 0; t < triangles; t++)
        {
            var pa = positions[_triangles[t * 3]];
            var pb = positions[_triangles[t * 3 + 1]];
            var pc = positions[_triangles[t * 3 + 2]];
            float area = float3.Cross(pb - pa, pc - pa).Length * 0.5f;
            running += float.IsFinite(area) ? area : 0f;
            _areas[t] = running;
        }
        _totalArea = running;
    }
}
