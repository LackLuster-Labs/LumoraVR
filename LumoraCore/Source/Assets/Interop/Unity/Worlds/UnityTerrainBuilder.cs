// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Lumora.Core.Assets.Interop.Unity;

// vertices are relative to the terrain corner - xlinka
internal sealed class UnityTerrainChunk
{
    public string Name = "";
    public PhosMesh Mesh = null!;
    public int Stride;
    public Uri? Uri;
}

internal static class UnityTerrainBuilder
{
    private const float Tolerance = 0.04f;
    private const float SkirtDrop = 0.6f;
    private const float ChunkMetres = 40f;

    public static List<UnityTerrainChunk> Build(UnityTerrainData data)
    {
        int cells = data.Resolution - 1;
        float spacing = MathF.Max(data.SampleScale.x, data.SampleScale.z);
        int chunk = 1;
        while (chunk < cells && chunk * spacing < ChunkMetres)
            chunk *= 2;
        var chunks = new List<UnityTerrainChunk>();
        for (int z = 0; z < cells; z += chunk)
        {
            for (int x = 0; x < cells; x += chunk)
            {
                int width = System.Math.Min(chunk, cells - x);
                int depth = System.Math.Min(chunk, cells - z);
                int stride = StrideFor(data, x, z, width, depth);
                chunks.Add(new UnityTerrainChunk
                {
                    Name = $"Chunk {x / chunk},{z / chunk}",
                    Mesh = BuildChunk(data, x, z, width, depth, stride),
                    Stride = stride,
                });
            }
        }
        return chunks;
    }

    // widest stride in samples that stays within tolerance of every sample it skips
    private static int StrideFor(UnityTerrainData data, int x0, int z0, int width, int depth)
    {
        int best = 1;
        for (int stride = 2; stride <= 16 && stride <= width && stride <= depth; stride *= 2)
        {
            if (width % stride != 0 || depth % stride != 0 || !Holds(data, x0, z0, width, depth, stride))
                break;
            best = stride;
        }
        return best;
    }

    private static bool Holds(UnityTerrainData data, int x0, int z0, int width, int depth, int stride)
    {
        for (int z = 0; z < depth; z += stride)
        {
            for (int x = 0; x < width; x += stride)
            {
                float h00 = data.HeightAt(x0 + x, z0 + z);
                float h10 = data.HeightAt(x0 + x + stride, z0 + z);
                float h01 = data.HeightAt(x0 + x, z0 + z + stride);
                float h11 = data.HeightAt(x0 + x + stride, z0 + z + stride);
                for (int j = 0; j <= stride; j++)
                {
                    float v = j / (float)stride;
                    for (int i = 0; i <= stride; i++)
                    {
                        float u = i / (float)stride;
                        float expected = u + v <= 1f
                            ? h00 + (h10 - h00) * u + (h01 - h00) * v
                            : h11 + (h01 - h11) * (1f - u) + (h10 - h11) * (1f - v);
                        if (MathF.Abs(data.HeightAt(x0 + x + i, z0 + z + j) - expected) > Tolerance)
                            return false;
                    }
                }
            }
        }
        return true;
    }

    private static PhosMesh BuildChunk(UnityTerrainData data, int x0, int z0, int width, int depth, int stride)
    {
        int columns = width / stride + 1;
        int rows = depth / stride + 1;
        int perimeter = 2 * (columns + rows);
        var mesh = new PhosMesh { HasNormals = true, HasTangents = true };
        mesh.HasUV0s = true;
        mesh.HasUV1s = true;
        mesh.IncreaseVertexCount(columns * rows + perimeter);
        var submesh = new PhosTriangleSubmesh(mesh);
        mesh.Submeshes.Add(submesh);

        var scale = data.SampleScale;
        int cells = data.Resolution - 1;
        void Vertex(int at, int sx, int sz, float drop)
        {
            mesh.RawPositions[at] = new float3(-sx * scale.x, data.HeightAt(sx, sz) - drop, sz * scale.z);
            float left = data.HeightAt(System.Math.Max(sx - 1, 0), sz), right = data.HeightAt(System.Math.Min(sx + 1, cells), sz);
            float back = data.HeightAt(sx, System.Math.Max(sz - 1, 0)), front = data.HeightAt(sx, System.Math.Min(sz + 1, cells));
            float dx = (right - left) / ((System.Math.Min(sx + 1, cells) - System.Math.Max(sx - 1, 0)) * scale.x);
            float dz = (front - back) / ((System.Math.Min(sz + 1, cells) - System.Math.Max(sz - 1, 0)) * scale.z);
            mesh.RawNormals[at] = new float3(dx, 1f, -dz).Normalized;
            var tangent = new float3(-1f, dx, 0f).Normalized;
            mesh.RawTangents[at] = new float4(tangent.x, tangent.y, tangent.z, 1f);
            mesh.SetUV(0, at, new float2(sx / (float)cells, sz / (float)cells));
            mesh.SetUV(1, at, new float2(sx / (float)cells, 1f - sz / (float)cells));
        }

        for (int j = 0; j < rows; j++)
            for (int i = 0; i < columns; i++)
                Vertex(j * columns + i, x0 + i * stride, z0 + j * stride, 0f);

        // front faces wind clockwise seen from above, and from outside for the skirt
        submesh.AddTriangles((columns - 1) * (rows - 1) * 2 + 2 * perimeter - 8);
        int index = 0;
        for (int j = 0; j + 1 < rows; j++)
        {
            for (int i = 0; i + 1 < columns; i++)
            {
                int a = j * columns + i, b = a + 1, c = a + columns, d = c + 1;
                submesh.SetTriangle(index++, a, c, b);
                submesh.SetTriangle(index++, b, c, d);
            }
        }

        int next = columns * rows;
        void Skirt(int fromX, int fromZ, int stepX, int stepZ, int count, bool flip)
        {
            int first = next;
            for (int k = 0; k < count; k++)
                Vertex(next++, x0 + (fromX + stepX * k) * stride, z0 + (fromZ + stepZ * k) * stride, SkirtDrop);
            for (int k = 0; k + 1 < count; k++)
            {
                int topA = (fromZ + stepZ * k) * columns + fromX + stepX * k;
                int topB = (fromZ + stepZ * (k + 1)) * columns + fromX + stepX * (k + 1);
                int lowA = first + k, lowB = first + k + 1;
                if (flip)
                {
                    submesh.SetTriangle(index++, topA, topB, lowA);
                    submesh.SetTriangle(index++, topB, lowB, lowA);
                }
                else
                {
                    submesh.SetTriangle(index++, topA, lowA, topB);
                    submesh.SetTriangle(index++, topB, lowA, lowB);
                }
            }
        }
        Skirt(0, 0, 1, 0, columns, true);
        Skirt(0, rows - 1, 1, 0, columns, false);
        Skirt(0, 0, 0, 1, rows, false);
        Skirt(columns - 1, 0, 0, 1, rows, true);
        return mesh;
    }
}
