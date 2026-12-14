// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Numerics;
using Lumora.Core.Logging;

namespace Lumora.Core.Assets;

public static partial class ModelImporter
{
    private readonly record struct BoneNodeCandidate(NodeData Node, Matrix4x4 World);
    private readonly record struct BoneNodeBind(Matrix4x4 Offset, List<Matrix4x4> MeshWorlds);

    private static Dictionary<string, NodeData> ResolveBoneNodes(Assimp.Scene scene, NodeData? tree, List<string> ambiguous)
    {
        var result = new Dictionary<string, NodeData>(StringComparer.Ordinal);
        if (tree == null)
            return result;
        var candidates = new Dictionary<string, List<BoneNodeCandidate>>(StringComparer.Ordinal);
        var meshWorlds = new Dictionary<int, List<Matrix4x4>>();
        Capture(scene.RootNode, tree, Matrix4x4.Identity);
        var binds = new Dictionary<string, List<BoneNodeBind>>(StringComparer.Ordinal);
        for (int i = 0; i < scene.MeshCount; i++)
        {
            var mesh = scene.Meshes[i];
            if (mesh == null || !mesh.HasBones || !meshWorlds.TryGetValue(i, out var owners))
                continue;
            foreach (var bone in mesh.Bones)
            {
                if (bone == null || !bone.HasVertexWeights || string.IsNullOrEmpty(bone.Name)
                    || !candidates.TryGetValue(bone.Name, out var choices) || choices.Count < 2)
                    continue;
                if (!binds.TryGetValue(bone.Name, out var samples))
                    binds[bone.Name] = samples = new List<BoneNodeBind>();
                samples.Add(new BoneNodeBind(bone.OffsetMatrix, owners));
            }
        }
        foreach (var (name, samples) in binds)
        {
            NodeData? best = null;
            double bestError = double.PositiveInfinity, nextError = double.PositiveInfinity;
            foreach (var candidate in candidates[name])
            {
                double error = BoneNodeError(candidate.World, samples);
                if (error < bestError)
                {
                    nextError = bestError;
                    bestError = error;
                    best = candidate.Node;
                }
                else if (error < nextError)
                    nextError = error;
            }
            // mesh objects can share a bloody name with a joint so the bind data picks it, never the hierarchy order - xlinka
            if (best != null && double.IsFinite(bestError) && bestError <= 1e-4
                && nextError - bestError > System.Math.Max(1e-8, System.Math.Abs(bestError) * 1e-3))
                result[name] = best;
            else
            {
                ambiguous.Add(name);
                Logger.Warn($"ModelImporter: ambiguous bone '{name}' has no reliable bind-pose match");
            }
        }
        return result;

        void Capture(Assimp.Node source, NodeData node, Matrix4x4 parent)
        {
            var world = parent * source.Transform;
            if (!candidates.TryGetValue(node.Name, out var named))
                candidates[node.Name] = named = new List<BoneNodeCandidate>();
            named.Add(new BoneNodeCandidate(node, world));
            foreach (int mesh in source.MeshIndices)
            {
                if (!meshWorlds.TryGetValue(mesh, out var owners))
                    meshWorlds[mesh] = owners = new List<Matrix4x4>();
                owners.Add(world);
            }
            if (node.Children == null)
                return;
            for (int i = 0; i < source.ChildCount && i < node.Children.Count; i++)
                Capture(source.Children[i], node.Children[i], world);
        }
    }

    private static double BoneNodeError(Matrix4x4 world, List<BoneNodeBind> samples)
    {
        double total = 0;
        foreach (var sample in samples)
        {
            var posed = world * sample.Offset;
            double closest = double.PositiveInfinity;
            foreach (var owner in sample.MeshWorlds)
                closest = System.Math.Min(closest, BoneMatrixError(posed, owner));
            total += closest;
        }
        return total / samples.Count;
    }

    private static double BoneMatrixError(Matrix4x4 actual, Matrix4x4 expected)
    {
        double sum = 0;
        Add(actual.M11, expected.M11); Add(actual.M12, expected.M12); Add(actual.M13, expected.M13); Add(actual.M14, expected.M14);
        Add(actual.M21, expected.M21); Add(actual.M22, expected.M22); Add(actual.M23, expected.M23); Add(actual.M24, expected.M24);
        Add(actual.M31, expected.M31); Add(actual.M32, expected.M32); Add(actual.M33, expected.M33); Add(actual.M34, expected.M34);
        Add(actual.M41, expected.M41); Add(actual.M42, expected.M42); Add(actual.M43, expected.M43); Add(actual.M44, expected.M44);
        return sum;

        void Add(float have, float want)
        {
            double delta = (double)have - want;
            sum += delta * delta / System.Math.Max(1d, (double)want * want);
        }
    }
}
