// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Linq;
using Lumora.Core.Phos.Collections;

namespace Lumora.Core.Phos;

public class PhosTriangleSubmesh : PhosSubmesh
{
    public override PhosTopology Topology => PhosTopology.Triangles;

    public override int IndicesPerElement => 3;

    public PhosTriangle this[int index] => GetTriangle(index);

    public PhosTriangleSubmesh(PhosMesh mesh) : base(mesh)
    {
    }

    public PhosTriangle AddTriangle()
    {
        IncreaseCount(1);
        return new PhosTriangle(Count - 1, this);
    }

    public void AddTriangles(int count, PhosTriangleCollection? triangles = null)
    {
        IncreaseCount(count);
        if (triangles != null)
        {
            triangles.Capacity = triangles.Count + count;
            for (int i = 0; i < count; i++)
            {
                triangles.Add(new PhosTriangle(Count - count + i, this));
            }
        }
    }

    public PhosTriangle AddTriangle(int v0, int v1, int v2)
    {
        PhosTriangle triangle = AddTriangle();
        triangle.Vertex0Index = v0;
        triangle.Vertex1Index = v1;
        triangle.Vertex2Index = v2;
        return triangle;
    }

    public PhosTriangle AddTriangle(PhosVertex v0, PhosVertex v1, PhosVertex v2)
    {
        return AddTriangle(v0.Index, v1.Index, v2.Index);
    }

    public void SetTriangle(int index, int v0, int v1, int v2)
    {
        VerifyIndex(index);
        index *= 3;
        indices[index] = v0;
        indices[index + 1] = v1;
        indices[index + 2] = v2;
    }

    public PhosTriangle GetTriangle(int index)
    {
        VerifyIndex(index);
        return new PhosTriangle(index, this);
    }

    public PhosTriangle GetTriangleUnsafe(int index)
    {
        return new PhosTriangle(index, this);
    }

    public void GetIndices(int index, out int v0, out int v1, out int v2)
    {
        VerifyIndex(index);
        GetIndicesUnsafe(index, out v0, out v1, out v2);
    }

    public void GetIndicesUnsafe(int index, out int v0, out int v1, out int v2)
    {
        index *= 3;
        v0 = indices[index];
        v1 = indices[index + 1];
        v2 = indices[index + 2];
    }

    public void Remove(PhosTriangle triangle)
    {
        Remove(triangle.Index);
    }

    public void Remove(PhosTriangleCollection triangles)
    {
        if (triangles.Count == 0) return;

        int[] indices = triangles.Select(t => t.IndexUnsafe).ToArray();

        Mesh.RemoveElements(indices, (index, count) =>
        {
            Remove(index, count);
        });
    }

    // Godot front faces wind clockwise
    public (PhosTriangle first, PhosTriangle second) AddQuadAsTriangles(int v0, int v1, int v2, int v3)
    {
        // Reverse winding order for Godot (clockwise when viewed from outside)
        PhosTriangle t0 = AddTriangle(v0, v2, v1);
        PhosTriangle t1 = AddTriangle(v0, v3, v2);
        return (t0, t1);
    }

    // Godot front faces wind clockwise
    public void SetQuadAsTriangles(int v0, int v1, int v2, int v3, int triangle0, int triangle1)
    {
        // Reverse winding order for Godot (clockwise when viewed from outside)
        SetTriangle(triangle0, v0, v2, v1);
        SetTriangle(triangle1, v0, v3, v2);
    }
}
