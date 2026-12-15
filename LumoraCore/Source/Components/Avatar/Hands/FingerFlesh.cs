// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Lumora.Core.Components.Avatar;

// average skin position per bone, in that bones own space. the last finger bone has no child to point at, so this
// is what says where the fingertip is, whatever pose the bones are in - xlinka
internal static class FingerFlesh
{
    private sealed class Centres
    {
        public float3[] Sums = System.Array.Empty<float3>();
        public float[] Weights = System.Array.Empty<float>();
    }

    private static readonly ConditionalWeakTable<PhosMesh, Centres> Measured = new();

    public static Dictionary<Slot, float3> Find(Slot avatar, HashSet<Slot> bones, List<SkinnedMeshRenderer> waiting)
    {
        var sums = new Dictionary<Slot, (float3 Sum, float Weight)>();
        foreach (var renderer in OwnParts.Components<SkinnedMeshRenderer>(avatar))
        {
            if (renderer == null || renderer.IsDestroyed || renderer.MeshAsset.Target == null)
                continue;
            if (renderer.MeshAsset.Asset?.MeshData is not { } mesh)
            {
                waiting.Add(renderer);
                continue;
            }
            if (!mesh.HasBoneBindings)
                continue;
            Centres? centres = null;
            for (int i = 0; i < mesh.BoneCount; i++)
            {
                var bone = renderer.ResolveBone(mesh, i);
                if (bone == null || !bones.Contains(bone))
                    continue;
                centres ??= Measured.GetValue(mesh, Measure);
                if (i >= centres.Weights.Length || centres.Weights[i] <= 0f)
                    continue;
                sums.TryGetValue(bone, out var had);
                sums[bone] = (had.Sum + centres.Sums[i], had.Weight + centres.Weights[i]);
            }
        }
        var found = new Dictionary<Slot, float3>(sums.Count);
        foreach (var pair in sums)
        {
            // less than 3 full vertex weights is stray skinning, not a fingertip
            if (pair.Value.Weight >= 3f)
                found[pair.Key] = pair.Value.Sum / pair.Value.Weight;
        }
        return found;
    }

    // once per mesh. only vertices a bone mostly owns, the ones shared with the segment before pull it back to the joint
    private static Centres Measure(PhosMesh mesh)
    {
        int bones = mesh.BoneCount;
        var centres = new Centres { Sums = new float3[bones], Weights = new float[bones] };
        var binds = new float4x4[bones];
        for (int i = 0; i < bones; i++)
            binds[i] = mesh.GetBoneBindPose(i);
        var positions = mesh.RawPositions;
        var bindings = mesh.RawBoneBindings;
        int count = System.Math.Min(mesh.VertexCount, System.Math.Min(positions.Length, bindings.Length));
        for (int v = 0; v < count; v++)
        {
            for (int j = 0; j < 4; j++)
            {
                float weight = bindings[v].boneWeights[j];
                int bone = (int)bindings[v].boneIndices[j];
                if (weight < 0.6f || bone < 0 || bone >= bones)
                    continue;
                centres.Sums[bone] += binds[bone].MultiplyPoint(positions[v]) * weight;
                centres.Weights[bone] += weight;
                break;
            }
        }
        return centres;
    }
}
