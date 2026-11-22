// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Lumora.Core.Components.Meshes;

// U runs round the rod, V from the first point (0) to the second (1)
public static class CappedTube
{
    public static int VertexCount(int sides) => (sides + 1) * 2 + sides * 2 + 2;

    public static int TriangleCount(int sides) => sides * 4;

    public static void Connect(PhosTriangleSubmesh submesh, int first, int sides)
    {
        int ringA = first;
        int ringB = ringA + sides + 1;
        int capA = ringB + sides + 1;
        int capB = capA + sides;
        int centreA = capB + sides;
        int centreB = centreA + 1;
        for (int i = 0; i < sides; i++)
        {
            submesh.AddQuadAsTriangles(ringA + i, ringA + i + 1, ringB + i + 1, ringB + i);
            int next = (i + 1) % sides;
            submesh.AddTriangle(centreA, capA + i, capA + next);
            submesh.AddTriangle(centreB, capB + next, capB + i);
        }
    }

    // normals, positions and UVs only, tangents are the caller's (PhosNormals.Tangents over the whole run)
    public static void Write(PhosMesh mesh, int first, int sides, float3 a, float3 b, float radius, float2 uvScale, float2 uvOffset)
    {
        float3 axis = b - a;
        float3 along = axis.LengthSquared > 1e-12f ? axis.Normalized : float3.Forward;
        float3 side = PhosNormals.Perpendicular(along);
        float3 up = float3.Cross(along, side);
        int ringB = first + sides + 1;
        int capA = ringB + sides + 1;
        int capB = capA + sides;
        for (int i = 0; i <= sides; i++)
        {
            float angle = MathF.PI * 2f * i / sides;
            float3 radial = side * MathF.Cos(angle) + up * MathF.Sin(angle);
            float u = (float)i / sides;
            Put(mesh, first + i, a + radial * radius, radial, new float2(u, 0f) * uvScale + uvOffset);
            Put(mesh, ringB + i, b + radial * radius, radial, new float2(u, 1f) * uvScale + uvOffset);
            if (i == sides)
                continue;
            var flat = new float2(MathF.Cos(angle) * 0.5f + 0.5f, 0.5f - MathF.Sin(angle) * 0.5f) * uvScale + uvOffset;
            Put(mesh, capA + i, a + radial * radius, -along, flat);
            Put(mesh, capB + i, b + radial * radius, along, flat);
        }
        var centre = new float2(0.5f, 0.5f) * uvScale + uvOffset;
        Put(mesh, capB + sides, a, -along, centre);
        Put(mesh, capB + sides + 1, b, along, centre);
    }

    private static void Put(PhosMesh mesh, int index, float3 position, float3 normal, float2 uv)
    {
        mesh.RawPositions[index] = position;
        mesh.RawNormals[index] = normal;
        mesh.RawUV0s[index] = uv;
    }
}
