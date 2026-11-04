// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Core.Phos.Collections;

namespace Lumora.Core.Phos;

public enum SphereShading
{
    Smooth,
    Flat
}

public class PhosSphere : PhosShape
{
    public PhosVertex FirstVertex;

    public float Radius = 0.5f;

    public int Segments = 32;

    public int Rings = 16;

    public float2 UVScale = float2.One;

    public SphereShading Shading = SphereShading.Smooth;

    // null = no vertex colors
    public color? Color;

    private int _segments;
    private int _rings;
    private SphereShading _shading;

    public static int CalculateVertexCount(int segments, int rings)
    {
        // Top cap: 1 vertex per segment
        // Middle rings: segments+1 vertices per ring (for UV wrap)
        // Bottom cap: 1 vertex per segment
        return segments + (rings - 1) * (segments + 1) + segments;
    }

    public static int CalculateTriangleCount(int segments, int rings)
    {
        // Top cap: segments triangles
        // Middle: (rings-2) * segments * 2 triangles
        // Bottom cap: segments triangles
        return segments + (rings - 2) * segments * 2 + segments;
    }

    public int TotalVertices => CalculateVertexCount(Segments, Rings);
    public int TotalTriangles => CalculateTriangleCount(Segments, Rings);

    public PhosSphere(PhosVertex firstVertex, int segments, int rings, SphereShading shading) : base(firstVertex.Mesh)
    {
        FirstVertex = firstVertex;
        _segments = segments;
        _rings = rings;
        _shading = shading;
        Segments = segments;
        Rings = rings;
        Shading = shading;
    }

    public PhosSphere(PhosTriangleSubmesh submesh, int segments, int rings, SphereShading shading = SphereShading.Smooth) : base(submesh.Mesh)
    {
        _segments = segments;
        _rings = rings;
        _shading = shading;
        Segments = segments;
        Rings = rings;
        Shading = shading;

        Mesh.HasNormals = true;
        Mesh.HasTangents = true;
        Mesh.HasUV0s = true;

        FirstVertex = AddSphereGeometry(submesh, segments, rings, AllTriangles);
    }

    public bool NeedsRegeneration => _segments != Segments || _rings != Rings || _shading != Shading;

    public override void Remove()
    {
        int vertCount = CalculateVertexCount(_segments, _rings);
        Mesh.RemoveVertices(FirstVertex.Index, vertCount, updateSubmeshes: false);
        base.Remove();
    }

    public override void Update()
    {
        Mesh.HasColors = Color.HasValue;
        UpdateSphereVertices(Mesh, FirstVertex.Index, Radius, _segments, _rings, UVScale, Position, Rotation, Color, _shading);
    }

    public static PhosVertex AddSphereGeometry(PhosTriangleSubmesh submesh, int segments, int rings, PhosTriangleCollection? triangles = null)
    {
        PhosMesh mesh = submesh.Mesh;
        int vertCount = CalculateVertexCount(segments, rings);
        int triCount = CalculateTriangleCount(segments, rings);

        mesh.IncreaseVertexCount(vertCount);
        PhosVertex firstVertex = mesh.GetVertex(mesh.VertexCount - vertCount);
        int firstVertexIndex = firstVertex.IndexUnsafe;

        int triIndex = 0;

        // Top cap triangles
        for (int s = 0; s < segments; s++)
        {
            PhosTriangle tri = submesh.AddTriangle();
            triangles?.Add(tri);

            int topVertex = firstVertexIndex + s;
            int nextRingStart = firstVertexIndex + segments;
            int v1 = nextRingStart + s;
            int v2 = nextRingStart + s + 1;

            submesh.SetTriangle(tri.IndexUnsafe, topVertex, v1, v2);
            triIndex++;
        }

        // Middle ring triangles
        for (int r = 0; r < rings - 2; r++)
        {
            int ringStart = firstVertexIndex + segments + r * (segments + 1);
            int nextRingStart = ringStart + (segments + 1);

            for (int s = 0; s < segments; s++)
            {
                int v0 = ringStart + s;         // top-left
                int v1 = ringStart + s + 1;     // top-right
                int v2 = nextRingStart + s;     // bottom-left
                int v3 = nextRingStart + s + 1; // bottom-right

                // First triangle (upper-left of quad)
                PhosTriangle tri1 = submesh.AddTriangle();
                triangles?.Add(tri1);
                submesh.SetTriangle(tri1.IndexUnsafe, v0, v2, v1);

                // Second triangle (lower-right of quad)
                PhosTriangle tri2 = submesh.AddTriangle();
                triangles?.Add(tri2);
                submesh.SetTriangle(tri2.IndexUnsafe, v1, v2, v3);

                triIndex += 2;
            }
        }

        // Bottom cap triangles
        int bottomCapStart = firstVertexIndex + segments + (rings - 2) * (segments + 1);
        int bottomVertex = bottomCapStart + (segments + 1);

        for (int s = 0; s < segments; s++)
        {
            PhosTriangle tri = submesh.AddTriangle();
            triangles?.Add(tri);

            int v1 = bottomCapStart + s;
            int v2 = bottomCapStart + s + 1;

            submesh.SetTriangle(tri.IndexUnsafe, bottomVertex + s, v2, v1);
            triIndex++;
        }

        return firstVertex;
    }

    public static void UpdateSphereVertices(PhosMesh mesh, int startIndex, float radius, int segments, int rings,
        float2 uvScale, float3? position, floatQ? rotation, color? color, SphereShading shading)
    {
        int index = startIndex;

        // Top cap vertices (one per segment, all at north pole)
        for (int s = 0; s < segments; s++)
        {
            float u = (s + 0.5f) / segments;
            SetSphereVertex(mesh, index++, 0f, u, radius, uvScale, position, rotation, color, shading);
        }

        // Middle ring vertices
        for (int r = 1; r < rings; r++)
        {
            float v = (float)r / rings;
            for (int s = 0; s <= segments; s++)
            {
                float u = (float)s / segments;
                SetSphereVertex(mesh, index++, v, u, radius, uvScale, position, rotation, color, shading);
            }
        }

        // Bottom cap vertices (one per segment, all at south pole)
        for (int s = 0; s < segments; s++)
        {
            float u = (s + 0.5f) / segments;
            SetSphereVertex(mesh, index++, 1f, u, radius, uvScale, position, rotation, color, shading);
        }
    }

    private static void SetSphereVertex(PhosMesh mesh, int index, float v, float u, float radius,
        float2 uvScale, float3? position, floatQ? rotation, color? color, SphereShading shading)
    {
        float theta = u * 2f * MathF.PI; // Longitude (0 to 2*PI)
        float phi = v * MathF.PI;         // Latitude (0 to PI, north to south)

        float sinPhi = MathF.Sin(phi);
        float cosPhi = MathF.Cos(phi);
        float sinTheta = MathF.Sin(theta);
        float cosTheta = MathF.Cos(theta);

        float3 normal = new float3(
            sinPhi * cosTheta,
            cosPhi,
            sinPhi * sinTheta
        );

        float3 pos = normal * radius;

        // along increasing texture U, which runs against theta (see the UV below)
        float3 tangent = new float3(
            sinTheta,
            0f,
            -cosTheta
        );

        if (rotation.HasValue)
        {
            pos = rotation.Value * pos;
            normal = rotation.Value * normal;
            tangent = rotation.Value * tangent;
        }

        if (position.HasValue)
        {
            pos += position.Value;
        }

        mesh.RawPositions[index] = pos;
        mesh.RawNormals[index] = normal;
        mesh.RawTangents[index] = new float4(tangent, 1f);
        // V=0 at the top pole, every texture here stores row 0 at the top
        // U runs against theta so a picture reads left to right from outside -xlinka
        mesh.RawUV0s[index] = new float2((1f - u) * uvScale.x, v * uvScale.y);

        if (color.HasValue)
        {
            mesh.RawColors[index] = color.Value;
        }
    }
}
