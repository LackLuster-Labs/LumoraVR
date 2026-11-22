// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;
using Lumora.Core.Phos;
using Lumora.Script;

namespace Lumora.Core.Components.Meshes;

// Width interpolates from StartWidth to EndWidth by distance along the line. Points use slot space unless WorldSpace transforms them into slot space on each build.
[ComponentCategory("Assets/Procedural Meshes")]
public class LineMesh : ProceduralMesh
{
    public const int MaxPoints = 1024;

    public readonly SyncFieldList<float3> Points;

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> StartWidth;

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> EndWidth;

    public readonly Sync<bool> WorldSpace;
    public readonly Sync<int> Sides;
    public readonly Sync<color> StartColor;
    public readonly Sync<color> EndColor;

    private float3[] _points = Array.Empty<float3>();
    private int _count;
    private float _startWidth, _endWidth;
    private int _sides;
    private color _startColor, _endColor;
    private PhosTriangleSubmesh? _submesh;
    private int _builtCount = -1, _builtSides = -1;

    public LineMesh()
    {
        Points = new SyncFieldList<float3>(this);
        StartWidth = new Sync<float>(this, 0.01f);
        EndWidth = new Sync<float>(this, 0.01f);
        WorldSpace = new Sync<bool>(this, false);
        Sides = new Sync<int>(this, 6);
        StartColor = new Sync<color>(this, color.White);
        EndColor = new Sync<color>(this, color.White);
    }

    public override void OnAwake()
    {
        base.OnAwake();
        new MeshListWatch<float3>(Points, MeshChanged);
        SubscribeToChanges(StartWidth);
        SubscribeToChanges(EndWidth);
        SubscribeToChanges(WorldSpace);
        SubscribeToChanges(Sides);
        SubscribeToChanges(StartColor);
        SubscribeToChanges(EndColor);
    }

    // choose local or world input according to the lines configured space without growing the point list - xlinka
    [SyncMethod]
    public void SetPoint(int index, float3 local, float3 world)
    {
        if ((uint)index >= (uint)Points.Count)
            return;
        var point = WorldSpace.Value ? world : local;
        if (Points[index] != point)
            Points[index] = point;
    }

    [SyncMethod]
    public int PointCount() => Points.Count;

    // new points start where the last one is
    [SyncMethod]
    public void SetPointCount(int count)
    {
        count = System.Math.Clamp(count, 0, MaxPoints);
        while (Points.Count > count)
            Points.RemoveAt(Points.Count - 1);
        var last = Points.Count > 0 ? Points[Points.Count - 1] : float3.Zero;
        while (Points.Count < count)
            Points.Add(last);
    }

    protected override void PrepareAssetUpdateData()
    {
        _count = MeshListWatch<float3>.Copy(Points, ref _points);
        if (WorldSpace.Value && Slot is { IsDestroyed: false } slot)
        {
            for (int i = 0; i < _count; i++)
                _points[i] = slot.GlobalPointToLocal(_points[i]);
        }
        _startWidth = Finite(StartWidth.Value);
        _endWidth = Finite(EndWidth.Value);
        _sides = System.Math.Clamp(Sides.Value, 3, 32);
        _startColor = StartColor.Value;
        _endColor = EndColor.Value;
    }

    protected override void UpdateMeshData(PhosMesh mesh)
    {
        int count = _count < 2 ? 0 : _count;
        bool topology = _submesh == null || count != _builtCount || _sides != _builtSides;
        if (topology)
        {
            mesh.Clear();
            mesh.HasNormals = true;
            mesh.HasColors = true;
            mesh.SetHasUV(0, true);
            mesh.IncreaseVertexCount(count * _sides);
            _submesh = new PhosTriangleSubmesh(mesh);
            mesh.Submeshes.Add(_submesh);
            _submesh.SetCount(count > 1 ? (count - 1) * _sides * 2 : 0);
            int triangle = 0;
            for (int i = 0; i + 1 < count; i++)
            {
                for (int side = 0; side < _sides; side++)
                {
                    int next = (side + 1) % _sides;
                    int a0 = i * _sides + side, a1 = i * _sides + next;
                    int b0 = (i + 1) * _sides + side, b1 = (i + 1) * _sides + next;
                    _submesh.SetTriangle(triangle++, a0, b0, a1);
                    _submesh.SetTriangle(triangle++, a1, b0, b1);
                }
            }
            _builtCount = count;
            _builtSides = _sides;
        }
        if (count > 0)
            BuildRings(mesh, count);
        uploadHint[MeshUploadHint.Flag.Geometry] = topology;
        uploadHint[MeshUploadHint.Flag.Normals] = true;
        uploadHint[MeshUploadHint.Flag.Colors] = true;
        uploadHint[MeshUploadHint.Flag.UV0] = true;
    }

    private void BuildRings(PhosMesh mesh, int count)
    {
        float total = 0f;
        var along = new float[count];
        for (int i = 1; i < count; i++)
        {
            total += (Finite(_points[i]) - Finite(_points[i - 1])).Length;
            along[i] = total;
        }
        for (int i = 0; i < count; i++)
        {
            var point = Finite(_points[i]);
            var ahead = i + 1 < count ? Finite(_points[i + 1]) - point : point - Finite(_points[i - 1]);
            var tangent = ahead.Length > 1e-6f ? ahead.Normalized : float3.Forward;
            float t = total > 1e-6f ? along[i] / total : i / (float)(count - 1);
            float radius = MathF.Max(0f, _startWidth + (_endWidth - _startWidth) * t) * 0.5f;
            var tint = new color(_startColor.r + (_endColor.r - _startColor.r) * t, _startColor.g + (_endColor.g - _startColor.g) * t,
                _startColor.b + (_endColor.b - _startColor.b) * t, _startColor.a + (_endColor.a - _startColor.a) * t);
            var up = MathF.Abs(float3.Dot(tangent, float3.Up)) > 0.95f ? float3.Right : float3.Up;
            var normal = float3.Cross(up, tangent);
            normal = normal.Length > 1e-6f ? normal.Normalized : float3.Right;
            var binormal = float3.Cross(tangent, normal);
            for (int side = 0; side < _sides; side++)
            {
                float angle = MathF.PI * 2f * side / _sides;
                var radial = normal * MathF.Sin(angle) + binormal * MathF.Cos(angle);
                int v = i * _sides + side;
                mesh.RawPositions[v] = point + radial * radius;
                mesh.RawNormals[v] = radial;
                mesh.RawColors[v] = tint;
                mesh.RawUV0s[v] = new float2(side / (float)_sides, t);
            }
        }
    }

    protected override void ClearMeshData()
    {
        _submesh = null;
        _builtCount = -1;
        _builtSides = -1;
    }

    private static float Finite(float value) => float.IsFinite(value) ? value : 0f;

    private static float3 Finite(float3 v) => new(Finite(v.x), Finite(v.y), Finite(v.z));
}
