// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Core.Phos;
using Lumora.Script;

namespace Lumora.Core.Components.Meshes;

// outer wall, top rim, inner wall, bottom rim, each revolved around Y. inner radius is clamped to the outer
[ComponentCategory("Assets/Meshes")]
public class HollowConeMesh : ProceduralMesh
{
    private const int Bands = 4;

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Height;

    [Quantity(typeof(DistanceKind))]
    [OldName("OuterRadiusBase")]
    public readonly Sync<float> OuterBottomRadius;

    [Quantity(typeof(DistanceKind))]
    [OldName("InnerRadiusBase")]
    public readonly Sync<float> InnerBottomRadius;

    [Quantity(typeof(DistanceKind))]
    [OldName("OuterRadiusTop")]
    public readonly Sync<float> OuterTopRadius;

    [Quantity(typeof(DistanceKind))]
    [OldName("InnerRadiusTop")]
    public readonly Sync<float> InnerTopRadius;

    public readonly Sync<int> Segments;

    public readonly Sync<float2> UVScale;

    private PhosTriangleSubmesh? _submesh;
    private int _firstVertex;
    private int _builtSegments;
    private int _segments;
    private float _height;
    private float _outerBase;
    private float _innerBase;
    private float _outerTop;
    private float _innerTop;
    private float2 _uvScale;

    public HollowConeMesh()
    {
        Height = new Sync<float>(this, 1f);
        OuterBottomRadius = new Sync<float>(this, 0.5f);
        InnerBottomRadius = new Sync<float>(this, 0.4f);
        OuterTopRadius = new Sync<float>(this, 0.25f);
        InnerTopRadius = new Sync<float>(this, 0.1f);
        Segments = new Sync<int>(this, 16);
        UVScale = new Sync<float2>(this, float2.One);
    }

    public override void OnAwake()
    {
        base.OnAwake();
        SubscribeToChanges(Height);
        SubscribeToChanges(OuterBottomRadius);
        SubscribeToChanges(InnerBottomRadius);
        SubscribeToChanges(OuterTopRadius);
        SubscribeToChanges(InnerTopRadius);
        SubscribeToChanges(Segments);
        SubscribeToChanges(UVScale);
    }

    protected override bool BuildsOffThread => true;

    protected override void PrepareAssetUpdateData()
    {
        _segments = System.Math.Clamp(Segments.Value, 3, 256);
        _height = Finite(Height.Value);
        _outerBase = Finite(OuterBottomRadius.Value);
        _innerBase = MathF.Min(_outerBase, Finite(InnerBottomRadius.Value));
        _outerTop = Finite(OuterTopRadius.Value);
        _innerTop = MathF.Min(_outerTop, Finite(InnerTopRadius.Value));
        _uvScale = UVScale.Value;
    }

    private static float Finite(float value) => float.IsFinite(value) ? MathF.Max(0f, value) : 0f;

    protected override void UpdateMeshData(PhosMesh mesh)
    {
        int ring = _segments + 1;
        bool setup = _submesh == null || _builtSegments != _segments;
        if (setup)
        {
            mesh.Clear();
            mesh.HasNormals = true;
            mesh.HasTangents = true;
            mesh.HasUV0s = true;
            _firstVertex = mesh.VertexCount;
            mesh.IncreaseVertexCount(ring * 2 * Bands);
            _submesh = new PhosTriangleSubmesh(mesh);
            mesh.Submeshes.Add(_submesh);
            for (int band = 0; band < Bands; band++)
            {
                int from = _firstVertex + band * ring * 2;
                int to = from + ring;
                for (int i = 0; i < _segments; i++)
                {
                    _submesh.AddTriangle(from + i, from + i + 1, to + i + 1);
                    _submesh.AddTriangle(from + i, to + i + 1, to + i);
                }
            }
            _builtSegments = _segments;
        }

        float half = _height * 0.5f;
        Band(mesh, 0, new float2(_outerBase, -half), new float2(_outerTop, half));
        Band(mesh, 1, new float2(_outerTop, half), new float2(_innerTop, half));
        Band(mesh, 2, new float2(_innerTop, half), new float2(_innerBase, -half));
        Band(mesh, 3, new float2(_innerBase, -half), new float2(_outerBase, -half));
        PhosNormals.Tangents(mesh, _submesh!, 0, _segments * 2 * Bands, _firstVertex, ring * 2 * Bands);
        meshChanges[MeshChanges.Part.Geometry] = setup;
    }

    // one profile edge (radius, height) to (radius, height), turned from +Z toward -X. the outward side is its
    // direction turned a quarter back so walls face out, rims face up and down and the hole faces in
    private void Band(PhosMesh mesh, int band, float2 from, float2 to)
    {
        int ring = _segments + 1;
        int first = _firstVertex + band * ring * 2;
        float2 edge = to - from;
        float length = MathF.Sqrt(edge.x * edge.x + edge.y * edge.y);
        float2 outward = length > 1e-9f ? new float2(edge.y / length, -edge.x / length) : new float2(1f, 0f);
        for (int i = 0; i <= _segments; i++)
        {
            float angle = (float)i / _segments * MathF.PI * 2f;
            var radial = new float3(-MathF.Sin(angle), 0f, MathF.Cos(angle));
            var normal = radial * outward.x + float3.Up * outward.y;
            float u = (float)i / _segments * _uvScale.x;
            Put(mesh, first + i, radial * from.x + float3.Up * from.y, normal, new float2(u, 1f));
            Put(mesh, first + ring + i, radial * to.x + float3.Up * to.y, normal, new float2(u, 1f - _uvScale.y));
        }
    }

    private static void Put(PhosMesh mesh, int index, float3 position, float3 normal, float2 uv)
    {
        mesh.RawPositions[index] = position;
        mesh.RawNormals[index] = normal;
        mesh.RawUV0s[index] = uv;
    }

    protected override void ClearMeshData()
    {
        _submesh = null;
    }
}
