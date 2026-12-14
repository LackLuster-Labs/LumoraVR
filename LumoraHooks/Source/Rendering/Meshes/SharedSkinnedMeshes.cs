// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using Lumora.Core.Phos;

namespace Lumora.Godot.Hooks;

// meshes are shared by asset data, omitted triangles and kept shapes. pose and weights belong to each instance
// and the mesh goes when its last lease ends - xlinka
internal static class SharedSkinnedMeshes
{
    // ShapeMap = the renderers shape index for each of the built meshs shapes, null when it carries all of them
    internal readonly record struct Built(ArrayMesh? Mesh, int ShapeCount, int[] SurfaceSubmeshes, int[]? ShapeMap);

    // which of the asset's shapes a build keeps, in order. every other one sits at a weight the gpu skips
    internal sealed class Bake : IEquatable<Bake>
    {
        public readonly int[] Kept;
        public readonly bool[] Left;
        public int Count => Left.Length;
        private readonly int _hash;

        public Bake(int[] kept, int count)
        {
            Kept = kept;
            Left = new bool[count];
            Array.Fill(Left, true);
            foreach (int k in kept)
                if (k >= 0 && k < count)
                    Left[k] = false;
            var hash = new HashCode();
            hash.Add(count);
            foreach (int k in kept)
                hash.Add(k);
            _hash = hash.ToHashCode();
        }

        public bool Equals(Bake? other)
            => other != null && _hash == other._hash && Count == other.Count && Kept.AsSpan().SequenceEqual(other.Kept);

        public override bool Equals(object? obj) => obj is Bake other && Equals(other);
        public override int GetHashCode() => _hash;
    }

    internal sealed class Lease
    {
        internal Entry? Entry;
        public Task<Built> Ready => Entry!.Ready;
        public Built Result => Entry!.Ready.IsCompletedSuccessfully ? Entry.Ready.Result : default;
    }

    internal sealed class Entry
    {
        public readonly PhosMesh Mesh;
        public readonly bool[]? Hidden;
        public readonly Bake? Bake;
        public readonly int Influences;
        public readonly Task<Built> Ready;
        public int Leases;

        public Entry(PhosMesh mesh, bool[]? hidden, Bake? bake, int influences, Task<Built> ready)
        {
            Mesh = mesh;
            Hidden = hidden;
            Bake = bake;
            Influences = influences;
            Ready = ready;
        }
    }

    private static readonly Dictionary<PhosMesh, List<Entry>> ByMesh = new(ReferenceEqualityComparer.Instance);

    public static int Meshes { get; private set; }

    // off means every renderer builds every shape. a switch for comparing the two, not a setting
    public static bool Baking { get; set; } = true;

    // build runs on a worker for the first lease of a (mesh, hidden, bake, bones per vertex) set, later leases wait
    // on that same build
    public static Lease Acquire(PhosMesh mesh, bool[]? hidden, Bake? bake, int influences, Func<Built> build)
    {
        lock (ByMesh)
            return AcquireLocked(mesh, hidden, bake, influences, build);
    }

    // the build already made for this set, or none, without starting one
    public static bool Has(PhosMesh mesh, bool[]? hidden, Bake? bake, int influences)
    {
        lock (ByMesh)
            return Find(mesh, hidden, bake, influences) != null;
    }

    private static Entry? Find(PhosMesh mesh, bool[]? hidden, Bake? bake, int influences)
    {
        if (!ByMesh.TryGetValue(mesh, out var list))
            return null;
        foreach (var e in list)
        {
            if (e.Influences == influences && SameHidden(e.Hidden, hidden) && Equals(e.Bake, bake))
                return e;
        }
        return null;
    }

    private static Lease AcquireLocked(PhosMesh mesh, bool[]? hidden, Bake? bake, int influences, Func<Built> build)
    {
        var entry = Find(mesh, hidden, bake, influences);
        if (entry == null)
        {
            if (!ByMesh.TryGetValue(mesh, out var list))
                ByMesh[mesh] = list = new List<Entry>(1);
            var copy = hidden == null ? null : (bool[])hidden.Clone();
            entry = new Entry(mesh, copy, bake, influences, Task.Run(() =>
            {
                try
                {
                    return build();
                }
                catch (Exception ex)
                {
                    Lumora.Core.Logging.Logger.Error($"SharedSkinnedMeshes: off-thread mesh build failed ({ex.Message}); the renderer builds its own.");
                    return default;
                }
            }));
            list.Add(entry);
            Meshes++;
        }
        entry.Leases++;
        return new Lease { Entry = entry };
    }

    public static void Release(Lease? lease)
    {
        var entry = lease?.Entry;
        if (entry == null)
            return;
        lease!.Entry = null;
        lock (ByMesh)
        {
            if (--entry.Leases > 0)
                return;
            if (ByMesh.TryGetValue(entry.Mesh, out var list))
            {
                list.Remove(entry);
                if (list.Count == 0)
                    ByMesh.Remove(entry.Mesh);
            }
            Meshes--;
        }
        if (entry.Ready.IsCompleted)
            ReleaseMesh(entry.Ready.Result.Mesh);
        else
            entry.Ready.ContinueWith(static t => ReleaseMesh(t.Result.Mesh), TaskScheduler.Default);
    }

    private static void ReleaseMesh(ArrayMesh? mesh)
    {
        if (mesh == null)
            return;
        // the last lease can end before its worker finishes and android frees gpu data with the frame - xlinka
        if (OperatingSystem.IsAndroid() && OS.GetThreadCallerId() != OS.GetMainThreadId())
            MainThreadWork.Post("skinned mesh release", mesh.Dispose);
        else
            mesh.Dispose();
    }

    private static bool SameHidden(bool[]? a, bool[]? b)
    {
        if (a == null || b == null)
            return a == null && b == null;
        return a.AsSpan().SequenceEqual(b);
    }
}
