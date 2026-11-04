// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Core.Phos.Collections;

namespace Lumora.Core.Phos;

// sides start at +Z and run toward -X, U rising around, V = 0 along the top edge. flat shading gives each side its
// own face vertices, without caps the ends stay open. LegacyLayout is what older saved cones use, sides from +X
// toward +Z, V counting up from the bottom
public class PhosCone : PhosShape
{
    public PhosVertex FirstVertex;

    public float RadiusBase = 0.5f;

    // 0 = a true cone
    public float RadiusTop = 0f;

    public float Height = 1f;

    public int Segments = 32;

    public float2 UVScale = new float2(1f, 1f);

    public color? Color;

    public readonly bool Caps;

    public readonly bool FlatShading;

    public readonly bool LegacyLayout;

    private readonly PhosTriangleSubmesh _submesh;
    private readonly int _segments;
    private readonly int _sideVertices;
    private int _totalVertices;
    private int _totalTriangles;
    private int _firstTriangle;

    public PhosCone(PhosTriangleSubmesh submesh, int segments = 32, bool caps = true, bool flatShading = false,
        bool legacyLayout = false) : base(submesh.Mesh)
    {
        _submesh = submesh;
        LegacyLayout = legacyLayout;
        Segments = segments;
        _segments = segments;
        Caps = caps;
        FlatShading = flatShading;
        _sideVertices = flatShading ? _segments * 4 : (_segments + 1) * 2;
        _totalVertices = _sideVertices + (caps ? (_segments + 2) * 2 : 0);
        _totalTriangles = _segments * 2 + (caps ? _segments * 2 : 0);

        Mesh.HasNormals = true;
        Mesh.HasTangents = true;
        Mesh.HasUV0s = true;

        FirstVertex = AddConeGeometry(submesh);
    }

    public override void Remove()
    {
        Mesh.RemoveVertices(FirstVertex.Index, _totalVertices, updateSubmeshes: false);
        base.Remove();
    }

    public override void Update()
    {
        Mesh.HasColors = Color.HasValue;
        UpdateConeVertices();
        if (LegacyLayout && !FlatShading)
            LegacyTangents();
        else
            PhosNormals.Tangents(Mesh, _submesh, _firstTriangle, _totalTriangles, FirstVertex.Index, _totalVertices);
    }

    // tangents a saved cone was drawn with, along rising U on the sides, +X on both caps
    private void LegacyTangents()
    {
        int index = FirstVertex.Index;
        for (int ring = 0; ring < 2; ring++)
        {
            for (int i = 0; i <= _segments; i++)
            {
                float angle = (float)i / _segments * MathF.PI * 2f;
                Mesh.RawTangents[index++] = new float4(-MathF.Sin(angle), 0f, MathF.Cos(angle), 1f);
            }
        }
        int caps = _totalVertices - _sideVertices;
        for (int i = 0; i < caps; i++)
            Mesh.RawTangents[index++] = new float4(1f, 0f, 0f, 1f);
    }

    private PhosVertex AddConeGeometry(PhosTriangleSubmesh submesh)
    {
        PhosMesh mesh = submesh.Mesh;

        mesh.IncreaseVertexCount(_totalVertices);
        PhosVertex firstVertex = mesh.GetVertex(mesh.VertexCount - _totalVertices);
        int firstVertexIndex = firstVertex.IndexUnsafe;

        int firstTriangle = 0;
        for (int i = 0; i < _totalTriangles; i++)
        {
            PhosTriangle triangle = submesh.AddTriangle();
            if (i == 0)
                firstTriangle = triangle.IndexUnsafe;
            AllTriangles?.Add(triangle);
        }
        _firstTriangle = firstTriangle;

        ConnectTriangles(firstVertexIndex, firstTriangle, submesh);
        return firstVertex;
    }

    private void ConnectTriangles(int firstVertex, int firstTriangle, PhosTriangleSubmesh submesh)
    {
        int triIndex = firstTriangle;

        for (int i = 0; i < _segments; i++)
        {
            int bl, br, tl, tr;
            if (FlatShading)
            {
                bl = firstVertex + i * 4;
                br = bl + 1;
                tl = bl + 2;
                tr = bl + 3;
            }
            else
            {
                bl = firstVertex + i;
                br = bl + 1;
                tl = firstVertex + (_segments + 1) + i;
                tr = tl + 1;
            }
            submesh.SetTriangle(triIndex++, bl, br, tr);
            submesh.SetTriangle(triIndex++, bl, tr, tl);
        }

        if (!Caps)
            return;

        int topCenterIndex = firstVertex + _sideVertices;
        int topRingStart = topCenterIndex + 1;
        for (int i = 0; i < _segments; i++)
            submesh.SetTriangle(triIndex++, topCenterIndex, topRingStart + i, topRingStart + i + 1);

        int bottomCenterIndex = topCenterIndex + _segments + 2;
        int bottomRingStart = bottomCenterIndex + 1;
        for (int i = 0; i < _segments; i++)
            submesh.SetTriangle(triIndex++, bottomCenterIndex, bottomRingStart + i + 1, bottomRingStart + i);
    }

    private float3 Around(float angle) => LegacyLayout
        ? new float3(MathF.Cos(angle), 0f, MathF.Sin(angle))
        : new float3(-MathF.Sin(angle), 0f, MathF.Cos(angle));

    private void UpdateConeVertices()
    {
        int first = FirstVertex.Index;
        int index = first;
        float halfHeight = Height / 2f;

        // outward side normal in the (radial, y) plane tilted by the slope, purely radial when dr = 0, tilts up as
        // the top narrows
        float dr = RadiusTop - RadiusBase;
        float slopeLen = MathF.Sqrt(Height * Height + dr * dr);
        float nr = slopeLen > 0f ? Height / slopeLen : 1f;
        float ny = slopeLen > 0f ? -dr / slopeLen : 0f;

        if (FlatShading)
        {
            for (int i = 0; i < _segments; i++)
            {
                for (int corner = 0; corner < 4; corner++)
                {
                    int step = i + (corner & 1);
                    bool top = corner >= 2;
                    float3 radial = Around((float)step / _segments * MathF.PI * 2f);
                    float3 pos = radial * (top ? RadiusTop : RadiusBase) + new float3(0f, top ? halfHeight : -halfHeight, 0f) + Position;
                    WriteVertex(index++, pos, float3.Up, Side(step, top));
                }
            }
            PhosNormals.Recalculate(Mesh, _submesh, _firstTriangle, _segments * 2);
        }
        else
        {
            for (int ring = 0; ring < 2; ring++)
            {
                bool top = ring == 1;
                for (int i = 0; i <= _segments; i++)
                {
                    float3 radial = Around((float)i / _segments * MathF.PI * 2f);
                    float3 pos = radial * (top ? RadiusTop : RadiusBase) + new float3(0f, top ? halfHeight : -halfHeight, 0f) + Position;
                    float3 normal = new float3(radial.x * nr, ny, radial.z * nr);
                    WriteVertex(index++, pos, normal, Side(i, top));
                }
            }
        }

        if (!Caps)
            return;

        for (int cap = 0; cap < 2; cap++)
        {
            bool top = cap == 0;
            float radius = top ? RadiusTop : RadiusBase;
            float y = top ? halfHeight : -halfHeight;
            float3 normal = top ? float3.Up : float3.Down;
            float invDiameter = radius > 0f ? 1f / (radius * 2f) : 0f;
            WriteVertex(index++, new float3(0f, y, 0f) + Position, normal, new float2(0.5f * UVScale.x, 0.5f * UVScale.y));
            for (int i = 0; i <= _segments; i++)
            {
                float3 radial = Around((float)i / _segments * MathF.PI * 2f) * radius;
                WriteVertex(index++, new float3(radial.x, y, radial.z) + Position, normal,
                    new float2((radial.x * invDiameter + 0.5f) * UVScale.x,
                        (LegacyLayout ? 0.5f + radial.z * invDiameter : 0.5f - radial.z * invDiameter) * UVScale.y));
            }
        }
    }

    private float2 Side(int step, bool top) => new float2((float)step / _segments * UVScale.x,
        LegacyLayout ? (top ? UVScale.y : 0f) : (top ? 1f - UVScale.y : 1f));

    private void WriteVertex(int index, float3 pos, float3 normal, float2 uv)
    {
        Mesh.RawPositions[index] = pos;
        Mesh.RawNormals[index] = normal;
        Mesh.RawUV0s[index] = uv;
        if (Color.HasValue)
            Mesh.RawColors[index] = Color.Value;
    }
}
