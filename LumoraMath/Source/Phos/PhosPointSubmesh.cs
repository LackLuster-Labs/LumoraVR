// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Linq;
using Lumora.Core.Phos.Collections;

namespace Lumora.Core.Phos;

public class PhosPointSubmesh : PhosSubmesh
{
    public override PhosTopology Topology => PhosTopology.Points;

    public override int IndicesPerElement => 1;

    public PhosPoint this[int index] => GetPoint(index);

    public PhosPointSubmesh(PhosMesh mesh) : base(mesh)
    {
    }

    public PhosPoint AddPoint()
    {
        IncreaseCount(1);
        return new PhosPoint(Count - 1, this);
    }

    public void AddPoints(int count, PhosPointCollection? points = null)
    {
        IncreaseCount(count);
        if (points != null)
        {
            points.Capacity = points.Count + count;
            for (int i = 0; i < count; i++)
            {
                points.Add(new PhosPoint(Count - count + i, this));
            }
        }
    }

    public PhosPoint AddPoint(int vertexIndex)
    {
        PhosPoint point = AddPoint();
        point.VertexIndex = vertexIndex;
        return point;
    }

    public PhosPoint AddPoint(PhosVertex vertex)
    {
        return AddPoint(vertex.Index);
    }

    public void SetPoint(int index, int vertexIndex)
    {
        VerifyIndex(index);
        indices[index] = vertexIndex;
    }

    public PhosPoint GetPoint(int index)
    {
        VerifyIndex(index);
        return new PhosPoint(index, this);
    }

    public PhosPoint GetPointUnsafe(int index)
    {
        return new PhosPoint(index, this);
    }

    public int GetIndex(int index)
    {
        VerifyIndex(index);
        return indices[index];
    }

    public int GetIndexUnsafe(int index)
    {
        return indices[index];
    }

    public void Remove(PhosPoint point)
    {
        Remove(point.Index);
    }

    public void Remove(PhosPointCollection points)
    {
        if (points.Count == 0) return;

        int[] indices = points.Select(p => p.IndexUnsafe).ToArray();

        Mesh.RemoveElements(indices, (index, count) =>
        {
            Remove(index, count);
        });
    }
}
