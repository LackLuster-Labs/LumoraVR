// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Lumora.Core.Components.Meshes;

// retain 3D corner positions but triangulate in the supplied plane facing away from its normal
// coincident consecutive corners remain unused vertices - xlinka
[ComponentCategory("Assets/Procedural Meshes")]
public class ConstrainedDelaunayMesh : ProceduralMesh
{
    // the outline in order, either way round
    public readonly SyncList<ProceduralMeshVertex> Vertices;

    public readonly SyncList<DelaunayHole> Holes;

    // fits the plane to the outline, TriangulationPlaneNormal then only picks which side it faces
    public readonly Sync<bool> AutoTriangulationPlane;

    public readonly Sync<float3> TriangulationCenter;

    public readonly Sync<float3> TriangulationPlaneNormal;

    // off = each vertexs own Normal
    public readonly Sync<bool> AutoNormals;

    // off = each vertexs own Tangent
    public readonly Sync<bool> AutoTangents;

    public int LastTriangleCount { get; private set; }

    private float3[] _positions = Array.Empty<float3>();
    private float3[] _normals = Array.Empty<float3>();
    private float4[] _tangents = Array.Empty<float4>();
    private color[] _colors = Array.Empty<color>();
    private readonly float2[][] _uvs = { Array.Empty<float2>(), Array.Empty<float2>(), Array.Empty<float2>(), Array.Empty<float2>() };
    private readonly List<int> _ringCounts = new();
    private int _total;
    private bool _autoPlane;
    private float3 _center;
    private float3 _planeNormal;
    private bool _autoNormals;
    private bool _autoTangents;

    private readonly PhosPolygonTriangulation _triangulation = new();
    private readonly List<int> _cut = new();
    private PhosTriangleSubmesh? _submesh;
    private int _builtVertices = -1;

    public ConstrainedDelaunayMesh()
    {
        Vertices = new SyncList<ProceduralMeshVertex>();
        Holes = new SyncList<DelaunayHole>();
        AutoTriangulationPlane = new Sync<bool>(this, true);
        TriangulationCenter = new Sync<float3>(this, float3.Zero);
        TriangulationPlaneNormal = new Sync<float3>(this, float3.Forward);
        AutoNormals = new Sync<bool>(this, true);
        AutoTangents = new Sync<bool>(this, true);
    }

    public override void OnAwake()
    {
        base.OnAwake();
        FollowVertices(Vertices);
        Holes.ElementsAdded += (list, index, count) =>
        {
            for (int i = index; i < index + count && i < list.Count; i++)
                FollowVertices(list.GetElement(i).HoleVertices);
            MeshChanged();
        };
        Holes.ElementsRemoved += (_, _, _) => MeshChanged();
        foreach (var hole in Holes)
            FollowVertices(hole.HoleVertices);
        SubscribeToChanges(AutoTriangulationPlane);
        SubscribeToChanges(TriangulationCenter);
        SubscribeToChanges(TriangulationPlaneNormal);
        SubscribeToChanges(AutoNormals);
        SubscribeToChanges(AutoTangents);
    }

    private void FollowVertices(SyncList<ProceduralMeshVertex> list)
    {
        list.ElementsAdded += (added, index, count) =>
        {
            for (int i = index; i < index + count && i < added.Count; i++)
                added.GetElement(i).Listen(MeshChanged);
            MeshChanged();
        };
        list.ElementsRemoved += (_, _, _) => MeshChanged();
        foreach (var vertex in list)
            vertex.Listen(MeshChanged);
    }

    protected override bool BuildsOffThread => true;

    protected override void PrepareAssetUpdateData()
    {
        // empty holes leave nothing in the mesh, short ones keep their vertices but cut nothing
        int total = Vertices.Count;
        foreach (var hole in Holes)
            total += hole.HoleVertices.Count;
        Ensure(total);

        _ringCounts.Clear();
        int at = Take(Vertices, 0);
        _ringCounts.Add(at);
        foreach (var hole in Holes)
        {
            if (hole.HoleVertices.Count == 0)
                continue;
            int start = at;
            at = Take(hole.HoleVertices, at);
            _ringCounts.Add(at - start);
        }
        _total = at;
        _autoPlane = AutoTriangulationPlane.Value;
        _center = TriangulationCenter.Value;
        _planeNormal = TriangulationPlaneNormal.Value;
        _autoNormals = AutoNormals.Value;
        _autoTangents = AutoTangents.Value;
    }

    private void Ensure(int size)
    {
        if (_positions.Length >= size)
            return;
        size = System.Math.Max(size, _positions.Length * 2);
        Array.Resize(ref _positions, size);
        Array.Resize(ref _normals, size);
        Array.Resize(ref _tangents, size);
        Array.Resize(ref _colors, size);
        for (int channel = 0; channel < 4; channel++)
            Array.Resize(ref _uvs[channel], size);
    }

    private int Take(SyncList<ProceduralMeshVertex> list, int at)
    {
        foreach (var vertex in list)
        {
            _positions[at] = vertex.Position.Value;
            _normals[at] = vertex.Normal.Value;
            _tangents[at] = vertex.Tangent.Value;
            _colors[at] = vertex.Color.Value;
            for (int channel = 0; channel < 4; channel++)
                _uvs[channel][at] = vertex.GetUV(channel);
            at++;
        }
        return at;
    }

    protected override void UpdateMeshData(PhosMesh mesh)
    {
        int total = _total;
        if (_submesh == null || total != _builtVertices)
        {
            mesh.Clear();
            mesh.HasNormals = true;
            mesh.HasTangents = true;
            mesh.HasColors = true;
            for (int channel = 0; channel < 4; channel++)
                mesh.SetHasUV(channel, true);
            mesh.IncreaseVertexCount(total);
            _submesh = new PhosTriangleSubmesh(mesh);
            mesh.Submeshes.Add(_submesh);
            _builtVertices = total;
        }
        var submesh = _submesh;

        var positions = mesh.RawPositions;
        var normals = mesh.RawNormals;
        var tangents = mesh.RawTangents;
        var colors = mesh.RawColors;
        for (int i = 0; i < total; i++)
        {
            positions[i] = Finite(_positions[i], float3.Zero);
            normals[i] = Finite(_normals[i], float3.Backward);
            tangents[i] = _tangents[i];
            colors[i] = _colors[i];
            for (int channel = 0; channel < 4; channel++)
                mesh.SetUV(channel, i, _uvs[channel][i]);
        }

        _cut.Clear();
        float3 normal = float3.Forward;
        int outline = _ringCounts.Count > 0 ? _ringCounts[0] : 0;
        if (outline >= 3)
        {
            normal = PlaneNormal(positions.AsSpan(0, outline));
            float3 alongU = PhosNormals.Perpendicular(normal);
            float3 alongW = float3.Cross(normal, alongU);
            _triangulation.Clear();
            int at = 0;
            for (int ring = 0; ring < _ringCounts.Count; ring++)
            {
                _triangulation.BeginRing();
                float2 last = new(float.NaN, float.NaN);
                for (int i = 0; i < _ringCounts[ring]; i++, at++)
                {
                    float3 offset = positions[at] - _center;
                    var flat = new float2(float3.Dot(offset, alongU), float3.Dot(offset, alongW));
                    if (Close(flat, last))
                        continue;
                    last = flat;
                    _triangulation.Add(flat, at);
                }
            }
            // counter-clockwise across U then W, with U x W = normal, is a face looking down -normal here
            _triangulation.Triangulate(_cut);
        }

        int triangles = _cut.Count / 3;
        submesh.SetCount(triangles);
        _cut.CopyTo(submesh.RawIndices);
        LastTriangleCount = triangles;

        if (triangles > 0)
        {
            if (_autoNormals)
            {
                // a vertex no triangle uses still gets the way the surface faces
                for (int i = 0; i < total; i++)
                    normals[i] = -normal;
                PhosNormals.Recalculate(mesh, submesh, 0, triangles);
            }
            if (_autoTangents)
                PhosNormals.Tangents(mesh, submesh, 0, triangles, 0, total);
        }
    }

    private float3 PlaneNormal(ReadOnlySpan<float3> outline)
    {
        float3 hint = _planeNormal.LengthSquared > 1e-20f && Finite(_planeNormal) ? _planeNormal.Normalized : float3.Forward;
        if (!_autoPlane)
            return hint;
        if (!PhosPolygonTriangulation.FitPlane(outline, out _, out var fit))
            return hint;
        float side = float3.Dot(fit, hint);
        if (MathF.Abs(side) > 1e-6f)
            return side < 0f ? -fit : fit;
        // hint lies in the plane, so either side is as good, take the one with its biggest axis negative so a flat
        // floor outline faces up
        float biggest = MathF.Abs(fit.x) >= MathF.Abs(fit.y) && MathF.Abs(fit.x) >= MathF.Abs(fit.z) ? fit.x
            : MathF.Abs(fit.y) >= MathF.Abs(fit.z) ? fit.y : fit.z;
        return biggest > 0f ? -fit : fit;
    }

    // same corner twice in a row, as the cut sees them on the plane
    private static bool Close(float2 a, float2 b) => Close(a.x, b.x) && Close(a.y, b.y);

    private static bool Close(float a, float b) => MathF.Abs(a - b) < MathF.Max(1e-6f * MathF.Max(MathF.Abs(a), MathF.Abs(b)), 1e-6f);

    private static bool Finite(float3 v) => float.IsFinite(v.x) && float.IsFinite(v.y) && float.IsFinite(v.z);

    private static float3 Finite(float3 v, float3 fallback) => Finite(v) ? v : fallback;

    protected override void ClearMeshData()
    {
        _submesh = null;
        _builtVertices = -1;
        LastTriangleCount = 0;
    }

    // sets the centre and normal from the outline, keeping the side the normal is on now
    [SyncMethod]
    public void AutoComputePlane()
    {
        int count = Vertices.Count;
        if (count == 0)
            return;
        var points = new float3[count];
        for (int i = 0; i < count; i++)
            points[i] = Vertices[i].Position.Value;
        if (!PhosPolygonTriangulation.FitPlane(points, out var centroid, out var normal))
            return;
        if (float3.Dot(normal, TriangulationPlaneNormal.Value) < 0f)
            normal = -normal;
        TriangulationCenter.Value = centroid;
        TriangulationPlaneNormal.Value = normal;
    }
}
