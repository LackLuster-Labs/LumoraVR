// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.InteropServices;
using System.Threading;
using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Lumora.Godot.Hooks;

// Measure UV0 density per submesh once on a worker. For skinned meshes also retain maximum vertex reach from the dominant bone. - xlinka
internal sealed class UvDensity
{
    private double[]? _submeshes;
    private float _reach;

    public bool Ready => Volatile.Read(ref _submeshes) != null;

    // mesh units
    public float Reach => Volatile.Read(ref _reach);

    // negative while still being worked out, NaN for a submesh with nothing to measure
    public double Of(int submesh)
    {
        var known = Volatile.Read(ref _submeshes);
        if (known == null)
            return -1.0;
        return (uint)submesh < (uint)known.Length ? known[submesh] : double.NaN;
    }

    public void Work(PhosMesh mesh)
    {
        double[] result;
        float reach = 0f;
        try
        {
            result = new double[mesh.Submeshes.Count];
            for (int i = 0; i < result.Length; i++)
                result[i] = Measure(mesh, mesh.Submeshes[i]);
            if (mesh.HasBoneBindings)
                reach = FarthestFromBone(mesh);
        }
        catch (Exception)
        {
            // mesh let go of while this was reading it so nothing known, every picture on it stays whole
            result = Array.Empty<double>();
        }
        Volatile.Write(ref _reach, reach);
        Volatile.Write(ref _submeshes, result);
    }

    public static double Measure(PhosMesh mesh, PhosSubmesh? submesh)
    {
        int vertices = mesh.VertexCount;
        var positions = mesh.RawPositions;
        var uvs = mesh.RawUV0s;
        if (submesh == null || submesh.Topology != PhosTopology.Triangles || submesh.IndexCount < 3 || vertices <= 0
            || positions == null || positions.Length < vertices || uvs.Length < vertices || submesh.RawIndices.Length < submesh.IndexCount)
            return double.NaN;
        return TextureStreamMath.CoveringDensity(
            MemoryMarshal.Cast<float3, float>(positions.AsSpan(0, vertices)),
            MemoryMarshal.Cast<float2, float>(uvs.AsSpan(0, vertices)),
            submesh.RawIndices.AsSpan(0, submesh.IndexCount),
            TextureStreamMath.Coverage);
    }

    // per drawn surface of a generated mesh, its triangle submeshes that hold indices in order. null past the
    // triangle limit and the sweep leaves its pictures whole
    public static double[]? Surfaces(PhosMesh mesh, int maxTriangles)
    {
        int triangles = 0, surfaces = 0;
        foreach (var submesh in mesh.Submeshes)
        {
            if (submesh == null || submesh.IndexCount <= 0 || submesh.Topology != PhosTopology.Triangles)
                continue;
            triangles += submesh.IndexCount / 3;
            surfaces++;
        }
        if (triangles > maxTriangles || surfaces == 0)
            return null;
        var result = new double[surfaces];
        int at = 0;
        foreach (var submesh in mesh.Submeshes)
        {
            if (submesh == null || submesh.IndexCount <= 0 || submesh.Topology != PhosTopology.Triangles)
                continue;
            result[at++] = Measure(mesh, submesh);
        }
        return result;
    }

    private static float FarthestFromBone(PhosMesh mesh)
    {
        int bones = mesh.BoneCount;
        var bindings = mesh.RawBoneBindings;
        var positions = mesh.RawPositions;
        int vertices = Math.Min(mesh.VertexCount, Math.Min(bindings?.Length ?? 0, positions?.Length ?? 0));
        if (bones <= 0 || vertices <= 0)
            return 0f;
        var rest = new float3[bones];
        for (int b = 0; b < bones; b++)
            rest[b] = mesh.GetBoneBindPose(b).Inverse.MultiplyPoint(float3.Zero);
        float most = 0f;
        for (int v = 0; v < vertices; v++)
        {
            var binding = bindings![v];
            int bone = (int)binding.boneIndices.x;
            float weight = binding.boneWeights.x;
            if (binding.boneWeights.y > weight) { weight = binding.boneWeights.y; bone = (int)binding.boneIndices.y; }
            if (binding.boneWeights.z > weight) { weight = binding.boneWeights.z; bone = (int)binding.boneIndices.z; }
            if (binding.boneWeights.w > weight) { weight = binding.boneWeights.w; bone = (int)binding.boneIndices.w; }
            if (!(weight > 0f) || (uint)bone >= (uint)bones)
                continue;
            var p = positions![v];
            var r = rest[bone];
            float dx = p.x - r.x, dy = p.y - r.y, dz = p.z - r.z;
            float distance = MathF.Sqrt(dx * dx + dy * dy + dz * dz);
            if (distance > most && float.IsFinite(distance))
                most = distance;
        }
        return most;
    }
}
