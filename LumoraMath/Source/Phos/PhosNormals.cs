// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers;
using Lumora.Core.Math;

namespace Lumora.Core.Phos;

// a front face winds so cross(b - a, c - a) points AWAY from its normal, see PhosTriangleSubmesh.AddQuadAsTriangles
public static class PhosNormals
{
    // area weighted so a thin sliver next to a big face barely bends the shared normal
    public static void Recalculate(PhosMesh mesh, PhosTriangleSubmesh submesh, int firstTriangle, int triangleCount)
    {
        var positions = mesh.RawPositions;
        var normals = mesh.RawNormals;
        int end = firstTriangle + triangleCount;
        for (int t = firstTriangle; t < end; t++)
        {
            submesh.GetIndicesUnsafe(t, out int a, out int b, out int c);
            normals[a] = float3.Zero;
            normals[b] = float3.Zero;
            normals[c] = float3.Zero;
        }
        for (int t = firstTriangle; t < end; t++)
        {
            submesh.GetIndicesUnsafe(t, out int a, out int b, out int c);
            float3 face = float3.Cross(positions[c] - positions[a], positions[b] - positions[a]);
            normals[a] += face;
            normals[b] += face;
            normals[c] += face;
        }
        for (int t = firstTriangle; t < end; t++)
        {
            submesh.GetIndicesUnsafe(t, out int a, out int b, out int c);
            normals[a] = Unit(normals[a], float3.Backward);
            normals[b] = Unit(normals[b], float3.Backward);
            normals[c] = Unit(normals[c], float3.Backward);
        }
    }

    // along rising U, w set so cross(normal, tangent) * w points up the picture (falling V) like the quad and sphere
    // vertices firstVertex..firstVertex + vertexCount must cover every index the triangles use
    public static void Tangents(PhosMesh mesh, PhosTriangleSubmesh submesh, int firstTriangle, int triangleCount,
        int firstVertex, int vertexCount)
    {
        var positions = mesh.RawPositions;
        var normals = mesh.RawNormals;
        var uvs = mesh.RawUV0s;
        var tangents = mesh.RawTangents;
        var alongU = ArrayPool<float3>.Shared.Rent(vertexCount);
        var alongV = ArrayPool<float3>.Shared.Rent(vertexCount);
        try
        {
            Array.Clear(alongU, 0, vertexCount);
            Array.Clear(alongV, 0, vertexCount);
            int end = firstTriangle + triangleCount;
            for (int t = firstTriangle; t < end; t++)
            {
                submesh.GetIndicesUnsafe(t, out int a, out int b, out int c);
                float3 e1 = positions[b] - positions[a];
                float3 e2 = positions[c] - positions[a];
                float2 d1 = uvs[b] - uvs[a];
                float2 d2 = uvs[c] - uvs[a];
                float r = d1.x * d2.y - d2.x * d1.y;
                if (MathF.Abs(r) < 1e-12f)
                    continue;
                float inv = 1f / r;
                float3 u = (e1 * d2.y - e2 * d1.y) * inv;
                float3 v = (e2 * d1.x - e1 * d2.x) * inv;
                alongU[a - firstVertex] += u;
                alongU[b - firstVertex] += u;
                alongU[c - firstVertex] += u;
                alongV[a - firstVertex] += v;
                alongV[b - firstVertex] += v;
                alongV[c - firstVertex] += v;
            }
            for (int i = 0; i < vertexCount; i++)
            {
                int vertex = firstVertex + i;
                float3 n = normals[vertex];
                float3 t = alongU[i] - n * float3.Dot(n, alongU[i]);
                if (t.LengthSquared < 1e-16f)
                    t = Perpendicular(n);
                t = t.Normalized;
                float w = float3.Dot(float3.Cross(n, t), alongV[i]) > 0f ? -1f : 1f;
                tangents[vertex] = new float4(t.x, t.y, t.z, w);
            }
        }
        finally
        {
            ArrayPool<float3>.Shared.Return(alongU);
            ArrayPool<float3>.Shared.Return(alongV);
        }
    }

    public static float3 Perpendicular(float3 n)
    {
        float3 axis = MathF.Abs(n.x) < 0.9f ? float3.Right : float3.Up;
        float3 t = float3.Cross(axis, n);
        return t.LengthSquared < 1e-16f ? float3.Right : t.Normalized;
    }

    private static float3 Unit(float3 v, float3 fallback)
    {
        float length = v.Length;
        return length > 1e-12f && float.IsFinite(length) ? v / length : fallback;
    }
}
