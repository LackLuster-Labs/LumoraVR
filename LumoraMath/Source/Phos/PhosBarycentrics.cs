// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Core.Phos;

// godot 4 has no geometry shader or barycentric builtin so this splits triangle corners and eats the vertex colours, bloody annoying - xlinka
public static class PhosBarycentrics
{
    public static bool Bake(PhosMesh mesh)
    {
        if (mesh == null || mesh.VertexCount == 0 || mesh.Submeshes.Count == 0)
            return false;

        var submeshIndices = new List<int[]>();
        int totalTriangles = 0;
        foreach (var submesh in mesh.Submeshes)
        {
            if (submesh.Topology != PhosTopology.Triangles)
                continue;

            int count = submesh.IndexCount;
            var indices = new int[count];
            System.Array.Copy(submesh.RawIndices, indices, count);
            submeshIndices.Add(indices);
            totalTriangles += count / 3;
        }

        if (totalTriangles == 0)
            return false;

        // snapshot before Clear, it drops the backing arrays
        int sourceCount = mesh.VertexCount;
        bool hasNormals = mesh.HasNormals;
        bool hasTangents = mesh.HasTangents;
        bool hasUVs = mesh.HasUV0s;

        var positions = Copy(mesh.RawPositions, sourceCount);
        var normals = hasNormals ? Copy(mesh.RawNormals, sourceCount) : null;
        var tangents = hasTangents ? Copy(mesh.RawTangents, sourceCount) : null;
        var uvs = hasUVs ? Copy(mesh.RawUV0s, sourceCount) : null;

        mesh.Clear();
        mesh.HasNormals = hasNormals;
        mesh.HasTangents = hasTangents;
        mesh.HasUV0s = hasUVs;
        mesh.HasColors = true;
        mesh.IncreaseVertexCount(totalTriangles * 3);

        var basis = new[]
        {
            new color(1f, 0f, 0f, 1f),
            new color(0f, 1f, 0f, 1f),
            new color(0f, 0f, 1f, 1f),
        };

        int write = 0;
        foreach (var indices in submeshIndices)
        {
            var submesh = new PhosTriangleSubmesh(mesh);
            mesh.Submeshes.Add(submesh);

            for (int i = 0; i + 2 < indices.Length; i += 3)
            {
                int start = write;
                for (int corner = 0; corner < 3; corner++)
                {
                    int source = indices[i + corner];
                    // index past the source buffer reads garbage, use vertex 0 so the wire cage keeps no hole
                    if ((uint)source >= (uint)sourceCount)
                        source = 0;

                    mesh.RawPositions[write] = positions[source];
                    if (normals != null) mesh.RawNormals[write] = normals[source];
                    if (tangents != null) mesh.RawTangents[write] = tangents[source];
                    if (uvs != null) mesh.RawUV0s[write] = uvs[source];
                    mesh.RawColors[write] = basis[corner];
                    write++;
                }

                PhosTriangle triangle = submesh.AddTriangle();
                submesh.SetTriangle(triangle.IndexUnsafe, start, start + 1, start + 2);
            }
        }

        return true;
    }

    private static T[] Copy<T>(T[] source, int count)
    {
        var result = new T[count];
        System.Array.Copy(source, result, count);
        return result;
    }
}
