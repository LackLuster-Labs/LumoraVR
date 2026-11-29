// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Lumora.Core.Components.Scripting;

// Batch surfaces preserve each card material and render priority. Only ScriptCardBatches writes this mesh.
internal sealed class ScriptCardBatchMesh
{
    // one card chunk's drawn mesh, where it goes in this mesh's space, and from Map on which surface each of its
    // triangle submeshes lands in, -1 for none
    internal readonly struct Part
    {
        public readonly PhosMesh Mesh;
        public readonly float4x4 Place;
        public readonly int Map;

        public Part(PhosMesh mesh, in float4x4 place, int map)
        {
            Mesh = mesh;
            Place = place;
            Map = map;
        }
    }

    private int[] _triangles = Array.Empty<int>();
    private int[] _filled = Array.Empty<int>();
    private PhosTriangleSubmesh[] _made = Array.Empty<PhosTriangleSubmesh>();

    // mesh made again from the parts, one triangle submesh per surface in surface order
    public void Fill(PhosMesh mesh, IReadOnlyList<Part> parts, IReadOnlyList<int> maps, int surfaces)
    {
        mesh.Clear();
        if (_triangles.Length < surfaces)
        {
            _triangles = new int[surfaces];
            _filled = new int[surfaces];
            _made = new PhosTriangleSubmesh[surfaces];
        }
        Array.Clear(_triangles, 0, surfaces);
        Array.Clear(_filled, 0, surfaces);

        bool normals = false, tangents = false;
        int channels = 0;
        int vertices = 0;
        foreach (var part in parts)
        {
            var source = part.Mesh;
            vertices += source.VertexCount;
            normals |= source.HasNormals;
            tangents |= source.HasTangents;
            channels = System.Math.Max(channels, source.UVChannelCount);
            int map = part.Map;
            foreach (var submesh in source.Submeshes)
            {
                if (submesh is not PhosTriangleSubmesh triangles)
                    continue;
                int surface = maps[map++];
                if (surface >= 0)
                    _triangles[surface] += triangles.Count;
            }
        }

        mesh.HasNormals = normals;
        mesh.HasTangents = tangents;
        mesh.HasColors = true;
        for (int channel = 0; channel < channels; channel++)
            mesh.SetHasUV(channel, true);
        mesh.IncreaseVertexCount(vertices);
        for (int surface = 0; surface < surfaces; surface++)
        {
            var made = new PhosTriangleSubmesh(mesh);
            mesh.Submeshes.Add(made);
            if (_triangles[surface] > 0)
                made.IncreaseCount(_triangles[surface]);
            _made[surface] = made;
        }

        int at = 0;
        foreach (var part in parts)
        {
            Copy(part, mesh, at, channels);
            int map = part.Map;
            foreach (var submesh in part.Mesh.Submeshes)
            {
                if (submesh is not PhosTriangleSubmesh triangles)
                    continue;
                int surface = maps[map++];
                if (surface < 0 || triangles.Count == 0)
                    continue;
                var into = _made[surface].RawIndices;
                var from = triangles.RawIndices;
                int start = _filled[surface];
                int count = triangles.IndexCount;
                for (int i = 0; i < count; i++)
                    into[start + i] = from[i] + at;
                _filled[surface] = start + count;
            }
            at += part.Mesh.VertexCount;
        }
        Array.Clear(_made, 0, surfaces);
    }

    // a part's vertices placed into this mesh's space, every channel the batch carries
    private static void Copy(in Part part, PhosMesh mesh, int at, int channels)
    {
        var source = part.Mesh;
        int count = source.VertexCount;
        var m = part.Place;
        var from = source.RawPositions;
        var to = mesh.RawPositions;
        for (int i = 0; i < count; i++)
        {
            var p = from[i];
            to[at + i] = new float3(
                m.c0.x * p.x + m.c1.x * p.y + m.c2.x * p.z + m.c3.x,
                m.c0.y * p.x + m.c1.y * p.y + m.c2.y * p.z + m.c3.y,
                m.c0.z * p.x + m.c1.z * p.y + m.c2.z * p.z + m.c3.z);
        }

        if (source.HasColors)
            Array.Copy(source.RawColors, 0, mesh.RawColors, at, count);
        else
            Array.Fill(mesh.RawColors, color.White, at, count);

        for (int channel = 0; channel < channels; channel++)
        {
            var into = Channel(mesh, channel);
            if (channel < source.UVChannelCount && Channel(source, channel) is { } uv && uv.Length >= count)
                Array.Copy(uv, 0, into, at, count);
            else
                Array.Fill(into, float2.Zero, at, count);
        }

        if (mesh.HasNormals)
        {
            var normals = mesh.RawNormals;
            if (source.HasNormals)
            {
                var given = source.RawNormals;
                for (int i = 0; i < count; i++)
                    normals[at + i] = Turn(m, given[i]).Normalized;
            }
            else
            {
                var facing = Turn(m, float3.Forward).Normalized;
                Array.Fill(normals, facing, at, count);
            }
        }

        if (mesh.HasTangents)
        {
            var tangents = mesh.RawTangents;
            if (source.HasTangents)
            {
                var given = source.RawTangents;
                for (int i = 0; i < count; i++)
                {
                    var t = given[i];
                    var turned = Turn(m, new float3(t.x, t.y, t.z)).Normalized;
                    tangents[at + i] = new float4(turned.x, turned.y, turned.z, t.w);
                }
            }
            else
            {
                Array.Fill(tangents, new float4(1f, 0f, 0f, 1f), at, count);
            }
        }
    }

    private static float2[] Channel(PhosMesh mesh, int channel) => channel switch
    {
        0 => mesh.RawUV0s,
        1 => mesh.RawUV1s,
        2 => mesh.RawUV2s,
        _ => mesh.RawUV3s,
    };

    private static float3 Turn(in float4x4 m, in float3 v)
        => new(m.c0.x * v.x + m.c1.x * v.y + m.c2.x * v.z,
            m.c0.y * v.x + m.c1.y * v.y + m.c2.y * v.z,
            m.c0.z * v.x + m.c1.z * v.y + m.c2.z * v.z);

}
