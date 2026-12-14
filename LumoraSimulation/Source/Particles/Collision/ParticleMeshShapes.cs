// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Lumora.Simulation.Particles.Collision;

// at most one tree and hull per mesh for its lifetime, access and snapshot on the world thread - xlinka
// big shapes build on workers while the old shape stays in use - xlinka
// same key as physics cooking, vertex array clear count and sizes, change none of those and it wont notice a bloody thing - xlinka
public sealed class ParticleMeshShapes
{
    // up to this many triangles or hull points it builds on the spot, past that on the pool. about 0.3 ms
    public const int InlineBuildLimit = 1024;

    // the hull is taken from at most this many vertices, spread over the mesh
    public const int MaxHullPoints = 65536;

    private static readonly ConditionalWeakTable<PhosMesh, ParticleMeshShapes> Cache = new();

    private static int _building;

    // shape builds in flight on the pool, all meshes together
    public static int Building => Volatile.Read(ref _building);

    private readonly record struct MeshKey(float3[] Positions, int ClearCount, int Vertices, int Indices);

    private sealed class Done<T> where T : class
    {
        public readonly MeshKey Key;
        public readonly T? Shape;
        public readonly int Request;

        public Done(MeshKey key, T? shape, int request)
        {
            Key = key;
            Shape = shape;
            Request = request;
        }
    }

    private readonly object _publishing = new();
    private Done<ParticleTriangleTree>? _tree;
    private MeshKey _treeAsked;
    private int _treeRequests;
    private Done<ParticleConvexShape>? _hull;
    private MeshKey _hullAsked;
    private int _hullRequests;

    public static ParticleMeshShapes Of(PhosMesh mesh) => Cache.GetValue(mesh, static _ => new ParticleMeshShapes());

    // null when the mesh has no triangles or before its first tree is built
    public ParticleTriangleTree? Tree(PhosMesh mesh)
    {
        var key = KeyOf(mesh);
        var done = Volatile.Read(ref _tree);
        if (done != null && done.Key == key)
            return done.Shape;
        if (_treeRequests > 0 && _treeAsked == key)
            return done?.Shape;
        _treeAsked = key;
        int request = ++_treeRequests;
        var corners = CopyTriangles(mesh, key.Indices, out int triangles);
        if (triangles <= InlineBuildLimit)
        {
            var tree = triangles > 0 ? ParticleTriangleTree.Build(corners, triangles) : null;
            Publish(ref _tree, new Done<ParticleTriangleTree>(key, tree, request));
            return tree;
        }
        Interlocked.Increment(ref _building);
        ThreadPool.UnsafeQueueUserWorkItem(static state =>
        {
            var (owner, key, corners, triangles, request) = state;
            try
            {
                var tree = ParticleTriangleTree.Build(corners, triangles);
                owner.Publish(ref owner._tree, new Done<ParticleTriangleTree>(key, tree, request));
            }
            finally
            {
                Interlocked.Decrement(ref _building);
            }
        }, (this, key, corners, triangles, request), preferLocal: false);
        return done?.Shape;
    }

    // null before the first hull is built
    public ParticleConvexShape? Hull(PhosMesh mesh)
    {
        var key = KeyOf(mesh);
        var done = Volatile.Read(ref _hull);
        if (done != null && done.Key == key)
            return done.Shape;
        if (_hullRequests > 0 && _hullAsked == key)
            return done?.Shape;
        _hullAsked = key;
        int request = ++_hullRequests;
        var points = CopyPoints(mesh);
        if (points.Count <= InlineBuildLimit)
        {
            var hull = ParticleConvexShape.FromPoints(points);
            Publish(ref _hull, new Done<ParticleConvexShape>(key, hull, request));
            return hull;
        }
        Interlocked.Increment(ref _building);
        ThreadPool.UnsafeQueueUserWorkItem(static state =>
        {
            var (owner, key, points, request) = state;
            try
            {
                var hull = ParticleConvexShape.FromPoints(points);
                owner.Publish(ref owner._hull, new Done<ParticleConvexShape>(key, hull, request));
            }
            finally
            {
                Interlocked.Decrement(ref _building);
            }
        }, (this, key, points, request), preferLocal: false);
        return done?.Shape;
    }

    // a late build for an older version of the mesh never replaces a newer one
    private void Publish<T>(ref Done<T>? slot, Done<T> result) where T : class
    {
        lock (_publishing)
        {
            var current = slot;
            if (current == null || current.Request < result.Request)
                Volatile.Write(ref slot, result);
        }
    }

    private static MeshKey KeyOf(PhosMesh mesh)
    {
        int indices = 0;
        var submeshes = mesh.Submeshes;
        for (int s = 0; s < submeshes.Count; s++)
        {
            if (submeshes[s].Topology == PhosTopology.Triangles)
                indices += submeshes[s].IndexCount;
        }
        return new MeshKey(mesh.RawPositions, mesh.ClearCount, mesh.VertexCount, indices);
    }

    private static float3[] CopyTriangles(PhosMesh mesh, int indexCount, out int triangles)
    {
        var corners = new float3[indexCount - indexCount % 3];
        var positions = mesh.RawPositions;
        int vertices = System.Math.Min(mesh.VertexCount, positions.Length);
        int write = 0;
        var submeshes = mesh.Submeshes;
        for (int s = 0; s < submeshes.Count; s++)
        {
            var submesh = submeshes[s];
            if (submesh.Topology != PhosTopology.Triangles)
                continue;
            var raw = submesh.RawIndices;
            int count = System.Math.Min(submesh.IndexCount, raw.Length);
            for (int i = 0; i + 2 < count; i += 3)
            {
                int a = raw[i], b = raw[i + 1], c = raw[i + 2];
                if ((uint)a >= (uint)vertices || (uint)b >= (uint)vertices || (uint)c >= (uint)vertices || write + 3 > corners.Length)
                    continue;
                corners[write++] = positions[a];
                corners[write++] = positions[b];
                corners[write++] = positions[c];
            }
        }
        triangles = write / 3;
        return corners;
    }

    private static List<float3> CopyPoints(PhosMesh mesh)
    {
        var positions = mesh.RawPositions;
        int count = System.Math.Min(mesh.VertexCount, positions.Length);
        int stride = count > MaxHullPoints ? (count + MaxHullPoints - 1) / MaxHullPoints : 1;
        var points = new List<float3>(count / stride + 1);
        for (int i = 0; i < count; i += stride)
            points.Add(positions[i]);
        return points;
    }
}
