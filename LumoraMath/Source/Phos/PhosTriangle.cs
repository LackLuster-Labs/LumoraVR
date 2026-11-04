// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Phos;

public struct PhosTriangle
{
    private int index;
    private int version;
    private PhosTriangleSubmesh submesh;

    public PhosTriangleSubmesh Submesh => submesh;

    public PhosMesh Mesh => submesh.Mesh;

    public int IndexUnsafe => index;

    public int Index
    {
        get
        {
            UpdateIndex();
            return index;
        }
    }

    public int Vertex0Index
    {
        get
        {
            UpdateIndex();
            return submesh.indices[index * 3];
        }
        set
        {
            UpdateIndex();
            submesh.indices[index * 3] = value;
        }
    }

    public int Vertex1Index
    {
        get
        {
            UpdateIndex();
            return submesh.indices[index * 3 + 1];
        }
        set
        {
            UpdateIndex();
            submesh.indices[index * 3 + 1] = value;
        }
    }

    public int Vertex2Index
    {
        get
        {
            UpdateIndex();
            return submesh.indices[index * 3 + 2];
        }
        set
        {
            UpdateIndex();
            submesh.indices[index * 3 + 2] = value;
        }
    }

    public PhosVertex Vertex0
    {
        get => Mesh.GetVertex(Vertex0Index);
        set => Vertex0Index = value.Index;
    }

    public PhosVertex Vertex1
    {
        get => Mesh.GetVertex(Vertex1Index);
        set => Vertex1Index = value.Index;
    }

    public PhosVertex Vertex2
    {
        get => Mesh.GetVertex(Vertex2Index);
        set => Vertex2Index = value.Index;
    }

    internal PhosTriangle(int index, PhosTriangleSubmesh submesh)
    {
        this.index = index;
        this.submesh = submesh;

        if (submesh.Mesh.TrackRemovals)
        {
            version = submesh.primitiveIDs[index];
        }
        else
        {
            version = submesh.PrimitivesVersion;
        }
    }

    internal bool UpdateIndex()
    {
        return submesh.UpdateIndex(ref version, ref index);
    }
}
