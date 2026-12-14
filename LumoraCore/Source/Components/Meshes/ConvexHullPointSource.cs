// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Assets;
using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Lumora.Core.Components.Meshes;

public static class ConvexHullPointSource
{
    public const int MaxSourcePoints = 65536;

    // asset-backed meshes decode asynchronously, false means not yet, not never
    public static bool IsReady(Component? source)
    {
        return source switch
        {
            ProceduralMesh procedural => procedural.PhosMesh != null,
            MeshProvider provider => provider.Asset?.MeshData != null,
            null => false,
            _ => false
        };
    }

    // the mesh itself, or the one a renderer draws, null for anything else
    public static Component? Resolve(Component? source)
    {
        return source switch
        {
            ProceduralMesh or MeshProvider => source,
            MeshRenderer renderer => renderer.Mesh.Target is ProceduralMesh or MeshProvider ? renderer.Mesh.Target : null,
            _ => null
        };
    }

    // null when there is none yet
    public static PhosMesh? GetMesh(Component? source)
    {
        return source switch
        {
            ProceduralMesh procedural => procedural.PhosMesh,
            MeshProvider provider => provider.Asset?.MeshData,
            _ => null
        };
    }

    // mesh vertex positions plus the explicit list, using both pads a mesh hull out to a few hand-placed extremes
    // a graph can write NaN or infinity into Points and one of those poisons the whole solve so they get dropped here
    public static void Gather(Component? source, SyncFieldList<float3>? explicitPoints, List<float3> output)
    {
        output.Clear();

        PhosMesh? mesh = GetMesh(source);
        if (mesh != null && mesh.VertexCount > 0)
        {
            var positions = mesh.RawPositions;
            int count = mesh.VertexCount;
            int stride = count > MaxSourcePoints ? (count + MaxSourcePoints - 1) / MaxSourcePoints : 1;
            for (int i = 0; i < count; i += stride)
            {
                if (Finite(positions[i]))
                    output.Add(positions[i]);
            }
        }

        if (explicitPoints != null)
        {
            for (int i = 0; i < explicitPoints.Count; i++)
            {
                float3 point = explicitPoints[i];
                if (Finite(point))
                    output.Add(point);
            }
        }
    }

    private static bool Finite(float3 p) => float.IsFinite(p.x) && float.IsFinite(p.y) && float.IsFinite(p.z);
}
