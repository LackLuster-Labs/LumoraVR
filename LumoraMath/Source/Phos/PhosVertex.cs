// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Core.Phos;

public struct PhosVertex
{
    private int index;
    private int version;
    private PhosMesh mesh;

    public PhosMesh Mesh => mesh;

    public int IndexUnsafe => index;

    public int Index
    {
        get
        {
            UpdateIndex();
            return index;
        }
    }

    public ref float3 PositionUnsafe => ref mesh.positions[index];

    public float3 Position
    {
        get
        {
            UpdateIndex();
            return mesh.positions[index];
        }
        set
        {
            UpdateIndex();
            mesh.positions[index] = value;
        }
    }

    public ref float3 NormalUnsafe => ref mesh.normals[index];

    public float3 Normal
    {
        get
        {
            UpdateIndex();
            mesh.CheckNormals();
            return mesh.normals[index];
        }
        set
        {
            UpdateIndex();
            mesh.HasNormals = true;
            mesh.normals[index] = value;
        }
    }

    public ref float4 Tangent4Unsafe => ref mesh.tangents[index];

    public float3 Tangent
    {
        get
        {
            return Tangent4.xyz;
        }
        set
        {
            Tangent4 = new float4(value.x, value.y, value.z, -1f);
        }
    }

    public float4 Tangent4
    {
        get
        {
            UpdateIndex();
            mesh.CheckTangents();
            return mesh.tangents[index];
        }
        set
        {
            UpdateIndex();
            mesh.HasTangents = true;
            mesh.tangents[index] = value;
        }
    }

    public ref color ColorUnsafe => ref mesh.colors[index];

    public color Color
    {
        get
        {
            UpdateIndex();
            mesh.CheckColors();
            return mesh.colors[index];
        }
        set
        {
            UpdateIndex();
            mesh.HasColors = true;
            mesh.colors[index] = value;
        }
    }

    public ref PhosBoneBinding BoneBindingUnsafe => ref mesh.boneBindings[index];

    public PhosBoneBinding BoneBinding
    {
        get
        {
            UpdateIndex();
            mesh.CheckBoneBindings();
            return mesh.boneBindings[index];
        }
        set
        {
            UpdateIndex();
            mesh.HasBoneBindings = true;
            mesh.boneBindings[index] = value;
        }
    }

    public ref float2 UV0Unsafe => ref mesh.uvChannels[0].uv2D![index];
    public ref float2 UV1Unsafe => ref mesh.uvChannels[1].uv2D![index];
    public ref float2 UV2Unsafe => ref mesh.uvChannels[2].uv2D![index];
    public ref float2 UV3Unsafe => ref mesh.uvChannels[3].uv2D![index];

    public float2 UV0
    {
        get => GetUV(0);
        set => SetUV(0, value);
    }

    public float2 UV1
    {
        get => GetUV(1);
        set => SetUV(1, value);
    }

    public float2 UV2
    {
        get => GetUV(2);
        set => SetUV(2, value);
    }

    public float2 UV3
    {
        get => GetUV(3);
        set => SetUV(3, value);
    }

    public bool FlagUnsafe
    {
        get => mesh.flags[index];
        set => mesh.flags[index] = value;
    }

    public bool Flag
    {
        get
        {
            UpdateIndex();
            mesh.CheckFlags();
            return mesh.flags[index];
        }
        set
        {
            UpdateIndex();
            mesh.HasFlags = true;
            mesh.flags[index] = value;
        }
    }

    internal PhosVertex(int index, PhosMesh mesh)
    {
        this.index = index;
        this.mesh = mesh;

        if (mesh.TrackRemovals)
        {
            version = mesh.vertexIDs[index];
        }
        else
        {
            version = mesh.VerticesVersion;
        }
    }

    public void Copy(PhosVertex other)
    {
        Position = other.Position;

        if (other.Mesh.HasNormals)
            Normal = other.Normal;

        if (other.Mesh.HasTangents)
            Tangent4 = other.Tangent4;

        if (other.Mesh.HasColors)
            Color = other.Color;

        for (int i = 0; i < other.Mesh.UVChannelCount; i++)
            SetUV(i, other.GetUV(i));

        if (other.Mesh.HasBoneBindings)
            BoneBinding = other.BoneBinding;
    }

    public float2 GetUV(int uvChannel)
    {
        UpdateIndex();
        mesh.CheckUV(uvChannel);
        return mesh.GetRawUVs(uvChannel)[index];
    }

    public void SetUV(int uvChannel, float2 uv)
    {
        UpdateIndex();
        mesh.SetHasUV(uvChannel, true);
        mesh.GetRawUVs(uvChannel)[index] = uv;
    }

    public float3 GetBlendShapePositionDelta(string key, int frame = 0)
    {
        UpdateIndex();
        // a frame only carries its sources channels and lookup doesnt pre-allocate, so an absent channel reads as no delta -xlinka
        var deltas = mesh.GetBlendShape(key).Frames[frame].positions;
        return index < deltas.Length ? deltas[index] : float3.Zero;
    }

    public void SetBlendShapePositionDelta(string key, float3 delta, int frame = 0)
    {
        UpdateIndex();
        var f = mesh.GetBlendShape(key).Frames[frame];
        f.EnsurePositions(System.Math.Max(mesh.VertexCount, index + 1));
        f.positions[index] = delta;
    }

    public float3 GetBlendShapeNormalDelta(string key, int frame = 0)
    {
        UpdateIndex();
        var deltas = mesh.GetBlendShape(key).Frames[frame].normals;
        return index < deltas.Length ? deltas[index] : float3.Zero;
    }

    public void SetBlendShapeNormalDelta(string key, float3 delta, int frame = 0)
    {
        UpdateIndex();
        mesh.GetBlendShape(key).Frames[frame].SetNormalDelta(index, delta);
    }

    public float3 GetBlendShapeTangentDelta(string key, int frame = 0)
    {
        UpdateIndex();
        var deltas = mesh.GetBlendShape(key).Frames[frame].tangents;
        return index < deltas.Length ? deltas[index] : float3.Zero;
    }

    public void SetBlendShapeTangentDelta(string key, float3 delta, int frame = 0)
    {
        UpdateIndex();
        mesh.GetBlendShape(key).Frames[frame].SetTangentDelta(index, delta);
    }

    // throws if the vertex was removed, true if the index was updated
    internal bool UpdateIndex()
    {
        if (version < 0)
        {
            // Using global version
            if (version != mesh.VerticesVersion)
            {
                throw new Exception($"Vertex has been invalidated, index: {index}");
            }
        }
        else
        {
            // Using per-vertex ID tracking
            if (version != mesh.vertexIDs[index])
            {
                int originalIndex = index;

                while (index > 0 && mesh.vertexIDs[index] > version)
                {
                    index--;
                }

                if (mesh.vertexIDs[index] != version)
                {
                    throw new Exception($"Vertex has been removed, original index: {originalIndex}, version: {version}");
                }

                return true;
            }
        }

        return false;
    }
}
