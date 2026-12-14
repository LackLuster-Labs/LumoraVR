// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Phos;

public struct PhosPoint
{
    private int index;
    private int version;
    private PhosPointSubmesh submesh;

    public PhosPointSubmesh Submesh => submesh;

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

    public int VertexIndex
    {
        get
        {
            UpdateIndex();
            return submesh.indices[index];
        }
        set
        {
            UpdateIndex();
            submesh.indices[index] = value;
        }
    }

    public PhosVertex Vertex
    {
        get => Mesh.GetVertex(VertexIndex);
        set => VertexIndex = value.Index;
    }

    internal PhosPoint(int index, PhosPointSubmesh submesh)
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
