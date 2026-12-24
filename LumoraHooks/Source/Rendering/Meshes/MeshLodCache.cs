// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Godot;
using Lumora.Core.Assets;
using Lumora.Core.Phos;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Godot.Hooks;

public sealed class MeshSurfaceLods
{
    public float[] Sizes = Array.Empty<float>();
    public int[][] Indices = Array.Empty<int[]>();

    public int Count => Sizes.Length;

    public long IndexTotal
    {
        get
        {
            long total = 0;
            foreach (var level in Indices)
                total += level?.LongLength ?? 0;
            return total;
        }
    }

    // keyed by screen-space error, what both the mesh and the importer expect
    public global::Godot.Collections.Dictionary? ToGodot()
    {
        if (Count == 0)
            return null;
        var dict = new global::Godot.Collections.Dictionary();
        for (int i = 0; i < Sizes.Length; i++)
        {
            var indices = Indices[i];
            if (indices == null || indices.Length == 0)
                continue;
            dict[Variant.From(Sizes[i])] = Variant.From(indices);
        }
        return dict.Count == 0 ? null : dict;
    }
}

public sealed class MeshLodSet
{
    public MeshSurfaceLods[] Surfaces = Array.Empty<MeshSurfaceLods>();

    public int TotalLevels
    {
        get
        {
            int total = 0;
            foreach (var surface in Surfaces)
                total += surface?.Count ?? 0;
            return total;
        }
    }

    public MeshSurfaceLods? For(int surface) =>
        (surface >= 0 && surface < Surfaces.Length) ? Surfaces[surface] : null;
}

public static class MeshLodCache
{
    // sealed files = keyed hash of the geometry key, no extension. plain key + these extensions still read,
    // background pass seals them
    public const string Extension = ".lvlod";
    public const string NameScope = "meshlod";

    // sidecar, which asset a blob came from and what the bake produced, sealed like the blob
    public const string MetadataExtension = ".lvlodmeta";
    public const string MetadataScope = "meshlodmeta";

    // under ~2k triangles the simplifier barely removes anything and the levels save less than the extra resident
    // index buffers cost
    public const int MinBakeTriangles = 2048;

    // the scene importers angles not knobs, other values visibly change mesh shape at the default threshold
    public const float NormalMergeAngle = 60f;
    public const float NormalSplitAngle = 25f;

    private const uint Magic = 0x4C4D564C; // "LVML" little-endian
    // 2 = surfaces carry only the vertices they use so every level is numbered against that subset, a level stored by
    // version 1 indexes the whole mesh -xlinka
    private const ushort ContainerVersion = 2;

    // LOD chain is roughly log2(indices) deep, anything past this is a corrupt blob
    private const int MaxLevelsPerSurface = 64;

    // ELIGIBILITY

    public static bool IsBakeableGeometry(PhosMesh? mesh, out int triangles, out string reason)
    {
        triangles = 0;
        reason = string.Empty;

        if (mesh == null || mesh.VertexCount == 0)
        {
            reason = "empty";
            return false;
        }

        if (mesh.HasBoneBindings)
        {
            reason = "skinned";
            return false;
        }

        if (mesh.BlendShapeCount > 0)
        {
            reason = "blend shapes";
            return false;
        }

        if (mesh.Submeshes.Count == 0)
        {
            reason = "no submeshes";
            return false;
        }

        foreach (var submesh in mesh.Submeshes)
        {
            if (submesh == null || submesh.IndexCount == 0)
                continue;
            if (submesh.IndicesPerElement != 3)
            {
                reason = "non-triangle topology";
                return false;
            }
            triangles += submesh.IndexCount / 3;
        }

        if (triangles < MinBakeTriangles)
        {
            reason = $"{triangles} triangles";
            return false;
        }

        return true;
    }

    // dynamic assets like trails, text runs, particle batches and canvases regenerate on every change so a bake gets
    // binned before its ever used
    public static bool IsBakeableAsset(IAsset? asset) =>
        asset is Asset concrete && concrete.AssetType == AssetType.Static;

    // ADDRESSING

    // normals and UV0 weigh into the error metric so meshes differing only there must not share a blob
    public static string BuildKey(PhosMesh mesh)
    {
        using var hasher = System.Security.Cryptography.IncrementalHash.CreateHash(
            System.Security.Cryptography.HashAlgorithmName.SHA256);

        Span<byte> header = stackalloc byte[16];
        BitConverter.TryWriteBytes(header[..4], ContainerVersion);
        BitConverter.TryWriteBytes(header.Slice(4, 4), mesh.VertexCount);
        BitConverter.TryWriteBytes(header.Slice(8, 4), mesh.Submeshes.Count);
        BitConverter.TryWriteBytes(header.Slice(12, 4), (int)(NormalMergeAngle * 1000f));
        hasher.AppendData(header);

        AppendSpan(hasher, mesh.RawPositions, mesh.VertexCount);
        AppendSpan(hasher, mesh.RawNormals, mesh.VertexCount);
        AppendSpan(hasher, mesh.RawUV0s, mesh.VertexCount);

        foreach (var submesh in mesh.Submeshes)
        {
            if (submesh == null)
                continue;
            AppendSpan(hasher, submesh.RawIndices, submesh.IndexCount);
        }

        return Convert.ToHexString(hasher.GetHashAndReset(), 0, 16).ToLowerInvariant();
    }

    private static void AppendSpan<T>(System.Security.Cryptography.IncrementalHash hasher, T[]? values, int count)
        where T : unmanaged
    {
        if (values == null || values.Length == 0 || count <= 0)
            return;
        int usable = System.Math.Min(count, values.Length);
        hasher.AppendData(MemoryMarshal.AsBytes(new ReadOnlySpan<T>(values, 0, usable)));
    }

    public static string? GetDirectory()
    {
        try
        {
            return Lumora.Core.Engine.Current?.LocalDB?.GetMeshCachePath();
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"MeshLodCache: no cache directory available: {ex.Message}");
            return null;
        }
    }

    public static string BlobPath(string directory, string key)
    {
        Lumora.Core.Persistence.LocalEncryption.WireSealedStorage();
        return Path.Combine(directory, Lumora.Nexus.Storage.SealedKeys.NameFor(NameScope, key));
    }

    // the cache budget reads the head of an older file with this, a chain TryLoad would refuse goes on the next trim
    // sidecars are text and name the container their blob was written in
    public static void RegisterFormat() => CacheFolder.SetFormat(CacheFolder.MeshLod, "lod" + ContainerVersion, IsCurrentFile);

    private static bool IsCurrentFile(ReadOnlySpan<byte> head, long length)
    {
        if (head.Length >= 6 && BitConverter.ToUInt32(head) == Magic)
            return BitConverter.ToUInt16(head[4..]) == ContainerVersion;
        var text = System.Text.Encoding.UTF8.GetString(head);
        return text.StartsWith("source=", StringComparison.Ordinal) && text.Contains($"\ncontainer={ContainerVersion}\n", StringComparison.Ordinal);
    }

    public static void RegisterSealing()
    {
        Lumora.Core.Assets.CacheSealing.Add("mesh LOD", async (pace, ct) =>
        {
            var directory = GetDirectory();
            var blobs = await Lumora.Core.Assets.CacheSealing.SealFolderAsync(directory, Extension, NameScope, pace, ct).ConfigureAwait(false);
            var sidecars = await Lumora.Core.Assets.CacheSealing.SealFolderAsync(directory, MetadataExtension, MetadataScope, pace, ct).ConfigureAwait(false);
            return (blobs.Files + sidecars.Files, blobs.Bytes + sidecars.Bytes);
        });
    }


    public static MeshLodSet? Bake(
        string? directory,
        string key,
        IReadOnlyList<global::Godot.Collections.Array> surfaces,
        string sourceLabel,
        IReadOnlySet<int>? skip = null)
    {
        if (surfaces == null || surfaces.Count == 0)
            return null;

        var start = DateTime.UtcNow;
        var generated = Generate(surfaces, skip);
        double bakeMs = (DateTime.UtcNow - start).TotalMilliseconds;

        if (generated == null)
            return null;

        if (!string.IsNullOrEmpty(directory))
            Store(directory!, key, generated, sourceLabel, bakeMs);

        LumoraLogger.Debug(
            $"MeshLodCache: baked {generated.TotalLevels} level(s) across {surfaces.Count} surface(s) in {bakeMs:0.#}ms for {sourceLabel}");
        return generated;
    }

    // GENERATION

    // importer mesh is only the simplifiers front door, no render server calls, safe on the load thread
    // a surface in skip never reaches it and keeps no levels -xlinka
    public static MeshLodSet? Generate(IReadOnlyList<global::Godot.Collections.Array> surfaces, IReadOnlySet<int>? skip = null)
    {
        if (surfaces == null || surfaces.Count == 0)
            return null;

        try
        {
            using var importer = new ImporterMesh();
            // the binding swaps a null for a fresh container and holds none during the native call, a collection
            // then can free one under the engine. ours, kept alive past the calls like AddSurfaces -xlinka
            var noShapes = new global::Godot.Collections.Array<global::Godot.Collections.Array>();
            var noLods = new global::Godot.Collections.Dictionary();
            var noBones = new global::Godot.Collections.Array();
            var baked = new List<int>(surfaces.Count);
            for (int i = 0; i < surfaces.Count; i++)
            {
                if (skip != null && skip.Contains(i))
                    continue;
                importer.AddSurface(Mesh.PrimitiveType.Triangles, surfaces[i], noShapes, noLods, null, $"s{i}");
                baked.Add(i);
            }
            if (baked.Count == 0)
                return null;

            importer.GenerateLods(NormalMergeAngle, NormalSplitAngle, noBones);
            System.GC.KeepAlive(noShapes);
            System.GC.KeepAlive(noLods);
            System.GC.KeepAlive(noBones);

            var set = new MeshLodSet { Surfaces = new MeshSurfaceLods[surfaces.Count] };
            for (int at = 0; at < baked.Count; at++)
            {
                int levels = importer.GetSurfaceLodCount(at);
                var lods = new MeshSurfaceLods
                {
                    Sizes = new float[levels],
                    Indices = new int[levels][],
                };
                for (int level = 0; level < levels; level++)
                {
                    lods.Sizes[level] = importer.GetSurfaceLodSize(at, level);
                    lods.Indices[level] = importer.GetSurfaceLodIndices(at, level);
                }
                set.Surfaces[baked[at]] = lods;
            }
            return set;
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"MeshLodCache: LOD generation failed, mesh stays at full detail: {ex.Message}");
            return null;
        }
    }

    // STORAGE

    public static bool TryLoad(string directory, string key, int surfaceCount, out MeshLodSet set)
    {
        set = null!;
        var path = BlobPath(directory, key);
        try
        {
            CacheUse.Touch(path);
            if (!File.Exists(path))
            {
                path = Path.Combine(directory, key + Extension);
                CacheUse.Touch(path);
                if (!File.Exists(path))
                    return false;
            }

            using var stream = Lumora.Nexus.Storage.SealedFile.OpenAny(path);
            using var reader = new BinaryReader(stream);

            if (reader.ReadUInt32() != Magic || reader.ReadUInt16() != ContainerVersion)
                return false;

            int storedSurfaces = reader.ReadUInt16();
            if (storedSurfaces != surfaceCount)
                return false;

            var loaded = new MeshLodSet { Surfaces = new MeshSurfaceLods[storedSurfaces] };
            for (int i = 0; i < storedSurfaces; i++)
            {
                int levels = reader.ReadInt32();
                if (levels < 0 || levels > MaxLevelsPerSurface)
                    return false;

                var lods = new MeshSurfaceLods
                {
                    Sizes = new float[levels],
                    Indices = new int[levels][],
                };
                for (int level = 0; level < levels; level++)
                {
                    lods.Sizes[level] = reader.ReadSingle();
                    int count = reader.ReadInt32();
                    if (count < 0 || (long)count * 4 > stream.Length - stream.Position)
                        return false;
                    var bytes = reader.ReadBytes(count * 4);
                    if (bytes.Length != count * 4)
                        return false;
                    var indices = new int[count];
                    Buffer.BlockCopy(bytes, 0, indices, 0, bytes.Length);
                    lods.Indices[level] = indices;
                }
                loaded.Surfaces[i] = lods;
            }

            set = loaded;
            // the sidecar ages with its blob
            CacheUse.Touch(SidecarPath(directory, key));
            return true;
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"MeshLodCache: unreadable LOD blob '{path}': {ex.Message}");
            return false;
        }
    }

    public static void Store(string directory, string key, MeshLodSet set, string sourceLabel, double bakeMs)
    {
        var path = BlobPath(directory, key);
        string? temp = null;
        CacheUse.Touch(path);
        try
        {
            Directory.CreateDirectory(directory);
            SweepOnce(directory);

            // write a temp file beside the target then move it, a crash mid-write must not leave a truncated blob a
            // later run loads as a LOD chain
            // temp name is unique per write, two assets with the same geometry can bake the same key at once
            temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            using (var stream = Lumora.Nexus.Storage.SealedFile.Create(temp))
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(Magic);
                writer.Write(ContainerVersion);
                writer.Write((ushort)set.Surfaces.Length);
                foreach (var surface in set.Surfaces)
                {
                    int levels = surface?.Count ?? 0;
                    writer.Write(levels);
                    for (int level = 0; level < levels; level++)
                    {
                        var indices = surface!.Indices[level] ?? Array.Empty<int>();
                        writer.Write(surface.Sizes[level]);
                        writer.Write(indices.Length);
                        writer.Write(MemoryMarshal.AsBytes(new ReadOnlySpan<int>(indices)));
                    }
                }
            }
            File.Move(temp, path, true);
            temp = null;

            WriteSidecar(directory, key, set, sourceLabel, bakeMs);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && File.Exists(path))
        {
            // another asset with the same geometry landed first and is being read, it's the same chain
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"MeshLodCache: could not cache LOD blob '{path}': {ex.Message}");
        }
        finally
        {
            if (temp != null)
            {
                try { File.Delete(temp); } catch { }
            }
        }
    }

    private static int _swept;

    // clears temp files killed runs left half-written, once per run. old ones only, another instance on this folder
    // may be mid-write
    private static void SweepOnce(string directory)
    {
        if (Interlocked.Exchange(ref _swept, 1) != 0)
            return;
        try
        {
            var cutoff = DateTime.UtcNow - TimeSpan.FromHours(1);
            foreach (var file in Directory.EnumerateFiles(directory, "*.tmp"))
            {
                try
                {
                    if (File.GetLastWriteTimeUtc(file) < cutoff)
                        File.Delete(file);
                }
                catch { }
            }
        }
        catch { }
    }

    private static string SidecarPath(string directory, string key) => Path.Combine(directory, Lumora.Nexus.Storage.SealedKeys.NameFor(MetadataScope, key));

    private static void WriteSidecar(string directory, string key, MeshLodSet set, string sourceLabel, double bakeMs)
    {
        var path = SidecarPath(directory, key);
        CacheUse.Touch(path);
        try
        {
            var text = new System.Text.StringBuilder();
            text.Append("source=").Append(sourceLabel).Append('\n');
            text.Append("baked=").Append(DateTime.UtcNow.ToString("O")).Append('\n');
            text.Append("bakeMs=").Append(bakeMs.ToString("0.#")).Append('\n');
            text.Append("container=").Append(ContainerVersion).Append('\n');
            text.Append("mergeAngle=").Append(NormalMergeAngle).Append('\n');
            text.Append("splitAngle=").Append(NormalSplitAngle).Append('\n');
            for (int i = 0; i < set.Surfaces.Length; i++)
            {
                var surface = set.Surfaces[i];
                text.Append("surface").Append(i).Append("=levels:").Append(surface?.Count ?? 0)
                    .Append(" indices:").Append(surface?.IndexTotal ?? 0).Append('\n');
            }
            Lumora.Nexus.Storage.SealedFile.WriteAllBytes(path, System.Text.Encoding.UTF8.GetBytes(text.ToString()));
        }
        catch (Exception ex)
        {
            LumoraLogger.Debug($"MeshLodCache: sidecar not written for '{key}': {ex.Message}");
        }
    }
}
