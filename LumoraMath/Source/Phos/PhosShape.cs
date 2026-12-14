// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Core.Phos.Collections;

namespace Lumora.Core.Phos;

public abstract class PhosShape
{
    public float3 Position;

    public floatQ Rotation = floatQ.Identity;

    public float3 Scale = float3.One;

    public PhosMesh Mesh { get; private set; } = null!;

    public PhosVertexCollection AllVertices { get; protected set; }

    public PhosTriangleCollection AllTriangles { get; protected set; }

    public PhosPointCollection AllPoints { get; protected set; }

    protected PhosShape(PhosMesh mesh)
    {
        UpdateMesh(mesh);
        AllVertices = new PhosVertexCollection();
        AllTriangles = new PhosTriangleCollection();
        AllPoints = new PhosPointCollection();
    }

    protected void UpdateMesh(PhosMesh mesh)
    {
        Mesh = mesh;
    }

    public abstract void Update();

    public virtual void Remove()
    {
        RemoveGeometry();
        Mesh = null!;
    }

    public virtual void RemoveGeometry()
    {
        Mesh.RemoveTriangles(AllTriangles);
        Mesh.RemovePoints(AllPoints);
        Mesh.RemoveVertices(AllVertices);
        AllTriangles.Clear();
        AllPoints.Clear();
        AllVertices.Clear();
    }

    protected void TransformVertices(bool normalsAndTangents)
    {
        if (Position == float3.Zero && Rotation == floatQ.Identity && Scale == float3.One)
        {
            return;
        }

        for (int i = 0; i < AllVertices.Count; i++)
        {
            PhosVertex vertex = AllVertices[i];

            float3 pos = vertex.Position * Scale;
            pos = Rotation * pos + Position;
            vertex.Position = pos;

            if (normalsAndTangents)
            {
                // Transform normal (only rotation)
                if (Mesh.HasNormals)
                {
                    float3 normal = vertex.Normal;
                    vertex.Normal = Rotation * normal;
                }

                // Transform tangent (only rotation)
                if (Mesh.HasTangents)
                {
                    float4 tangent = vertex.Tangent4;
                    vertex.Tangent4 = new float4(Rotation * tangent.xyz, tangent.w);
                }
            }
        }
    }
}
