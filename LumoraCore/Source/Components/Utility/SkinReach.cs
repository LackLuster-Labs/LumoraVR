// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Lumora.Core.Components;

// cache bind-space support vertices in 42 directions per bone to avoid scanning skinned meshes each frame - xlinka
public sealed class SkinReach
{
    // a vertex counts for every bone carrying at least this much of it, same cut the plate always used
    private const float MinWeight = 0.2f;
    private static readonly float3[] Directions = Spread(42);
    private static readonly ConditionalWeakTable<PhosMesh, Build> Builds = new();

    private readonly float3[][] _points;

    private SkinReach(float3[][] points) => _points = points;

    // bind space points for one mesh bone, empty for a bone nobody asked about or with nothing on it
    public ReadOnlySpan<float3> Points(int bone) => bone >= 0 && bone < _points.Length ? _points[bone] : default;

    private sealed class Build
    {
        public Task<SkinReach?> Task = null!;
        public bool[] Asked = null!;
        public int ClearCount;
        public int VertexCount;
    }

    // null while a worker is still on it, ask again later. asked is by mesh bone index
    public static SkinReach? For(PhosMesh? mesh, bool[] asked)
    {
        if (mesh == null || !mesh.HasBoneBindings || mesh.VertexCount == 0)
            return null;
        Build? build;
        lock (Builds)
        {
            Builds.TryGetValue(mesh, out build);
            bool current = build != null && build.ClearCount == mesh.ClearCount && build.VertexCount == mesh.VertexCount;
            if (!current || !Covers(build!.Asked, asked))
            {
                // two plates after different bones of one mesh get one build covering both
                build = Start(mesh, current ? Union(build!.Asked, asked) : (bool[])asked.Clone());
                Builds.AddOrUpdate(mesh, build);
            }
        }
        return build.Task.IsCompletedSuccessfully ? build.Task.Result : null;
    }

    // the arrays and binds are taken here on the frame, the worker never touches the mesh's lists
    private static Build Start(PhosMesh mesh, bool[] asked)
    {
        int bones = System.Math.Min(System.Array.LastIndexOf(asked, true) + 1, mesh.BoneCount);
        var binds = new float4x4[bones];
        for (int i = 0; i < bones; i++)
        {
            if (asked[i])
                binds[i] = mesh.GetBoneBindPose(i);
        }
        var positions = mesh.RawPositions;
        var bindings = mesh.RawBoneBindings;
        int count = System.Math.Min(mesh.VertexCount, System.Math.Min(positions.Length, bindings.Length));
        int clears = mesh.ClearCount;
        var build = new Build { Asked = asked, ClearCount = clears, VertexCount = mesh.VertexCount };
        build.Task = Task.Run(() => Gather(mesh, positions, bindings, count, binds, asked, clears));
        return build;
    }

    private static SkinReach? Gather(PhosMesh mesh, float3[] positions, PhosBoneBinding[] bindings, int count, float4x4[] binds, bool[] asked, int clears)
    {
        int bones = binds.Length;
        int spread = Directions.Length;
        var row = new int[bones];
        int used = 0;
        for (int b = 0; b < bones; b++)
            row[b] = asked[b] ? spread * used++ : -1;
        var best = new float[spread * used];
        var at = new float3[spread * used];
        Array.Fill(best, float.NegativeInfinity);

        for (int v = 0; v < count; v++)
        {
            var binding = bindings[v];
            for (int j = 0; j < 4; j++)
            {
                int bone = (int)binding.boneIndices[j];
                if (bone < 0 || bone >= bones || row[bone] < 0 || binding.boneWeights[j] < MinWeight)
                    continue;
                var point = binds[bone].MultiplyPoint(positions[v]);
                int start = row[bone];
                for (int d = 0; d < spread; d++)
                {
                    var direction = Directions[d];
                    float reach = point.x * direction.x + point.y * direction.y + point.z * direction.z;
                    if (reach > best[start + d])
                    {
                        best[start + d] = reach;
                        at[start + d] = point;
                    }
                }
            }
        }

        // cleared or refilled under the worker means it read half of one, bin it and the next ask builds again
        if (mesh.ClearCount != clears)
            return null;

        var points = new float3[bones][];
        var kept = new List<float3>(spread);
        for (int b = 0; b < bones; b++)
        {
            points[b] = Array.Empty<float3>();
            if (row[b] < 0)
                continue;
            kept.Clear();
            for (int d = 0; d < spread; d++)
            {
                int i = row[b] + d;
                if (float.IsFinite(best[i]) && !kept.Contains(at[i]))
                    kept.Add(at[i]);
            }
            if (kept.Count > 0)
                points[b] = kept.ToArray();
        }
        return new SkinReach(points);
    }

    private static bool Covers(bool[] have, bool[] want)
    {
        for (int i = 0; i < want.Length; i++)
        {
            if (want[i] && (i >= have.Length || !have[i]))
                return false;
        }
        return true;
    }

    private static bool[] Union(bool[] a, bool[] b)
    {
        var union = new bool[System.Math.Max(a.Length, b.Length)];
        for (int i = 0; i < union.Length; i++)
            union[i] = (i < a.Length && a[i]) || (i < b.Length && b[i]);
        return union;
    }

    // even spread over the sphere, golden angle spiral
    private static float3[] Spread(int count)
    {
        var directions = new float3[count];
        float turn = MathF.PI * (3f - MathF.Sqrt(5f));
        for (int i = 0; i < count; i++)
        {
            float y = 1f - 2f * (i + 0.5f) / count;
            float across = MathF.Sqrt(1f - y * y);
            directions[i] = new float3(MathF.Cos(turn * i) * across, y, MathF.Sin(turn * i) * across);
        }
        return directions;
    }
}
