// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Godot;
using Lumora.Core;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Phos;
using Lumora.Core.Logging;
using System;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace Lumora.Godot.Hooks;

// a procedural mesh is an asset and draws nothing itself, a MeshRenderer, soft body or particle system pointing at it
// draws it -xlinka
#nullable enable
[ImplementableHook(
    typeof(ProceduralMesh),
    typeof(Lumora.Core.Components.Meshes.BoxMesh),
    typeof(Lumora.Core.Components.Meshes.QuadMesh),
    typeof(Lumora.Core.Components.Meshes.CylinderMesh),
    typeof(Lumora.Core.Components.Meshes.SphereMesh),
    typeof(Lumora.Core.Components.TextRenderer))]
public class MeshHook : ComponentHook<ProceduralMesh>
{
    private ArrayMesh? godotMesh;
    private bool _loggedNoIndexWarning;
    private bool _loggedNoVertexWarning;
    private bool _loggedBadIndexError;
    private bool _loggedNaNVertexError;
    private bool _loggedSurfaceOverflow;

    private const int MaxGodotMeshSurfaces = 256;

    // scratch buffers, grow only. a soft body re-uploads every frame and fresh arrays each time churn the GC into
    // shitty hitches -xlinka
    private Vector3[]? _posBuf;
    private Vector3[]? _normBuf;
    private float[]? _tanBuf;
    private Color[]? _colBuf;
    private Vector2[]? _uvBuf;
    private Vector2[]? _uv1Buf;
    private float[]? _extraUV;
    private int[]? _idxBuf;

    // one surface's slice of each channel from the buffers above, grow only too
    private Vector3[]? _partPos;
    private Vector3[]? _partNorm;
    private float[]? _partTan;
    private Color[]? _partCol;
    private Vector2[]? _partUV0;
    private Vector2[]? _partUV1;
    private readonly SurfaceSubset _subset = new();

    // set by ConvertChannels for the upload in progress
    private bool _hasNormals, _hasTangents, _hasColors, _hasUV0, _hasUV1;

    private global::Godot.Collections.Array? _surfaceArrays;

    public static IHook<ProceduralMesh> Constructor()
    {
        return new MeshHook();
    }

    public override void Initialize()
    {
        Lumora.Core.Logging.Logger.Debug($"MeshHook.Initialize: Starting for component on slot '{Owner?.Slot?.SlotName?.Value}'");

        UISurfacePacker.Install();
        godotMesh = new ArrayMesh();

        if (Owner!.PhosMesh != null && UploadMesh(Owner.PhosMesh, Owner.UploadHint))
            NotifyRenderer();
    }

    public ArrayMesh? GodotMesh => godotMesh;

    // surface count going 0->N is invisible to the MeshRenderer's SyncRef change path so re-apply it by hand -xlinka
    private void NotifyRenderer()
    {
        Owner.Slot?.GetComponent<Lumora.Core.Components.MeshRenderer>()?.FlagSurfacesDirty();
    }

    public override void ApplyChanges()
    {
        if (Owner.IsDirty && Owner.PhosMesh != null)
        {
            bool uploaded = UploadMesh(Owner.PhosMesh, Owner.UploadHint);
            Owner.ClearDirty();

            // empty -> populated is invisible to the renderers SyncRef change path
            // a joiner holds the empty mesh forever without this re-drive, lovely -xlinka
            if (uploaded)
                NotifyRenderer();
        }
    }

    public override void Destroy(bool destroyingWorld)
    {
        if (!destroyingWorld)
        {
            if (ReleaseEntry() && godotMesh != null)
            {
                godotMesh.Dispose();
            }
        }
        else if (ReleaseEntry() && godotMesh != null)
        {
            // left to the finalizer the free comes from its thread and a whole worlds meshes land in one random
            // renderer call a full collection later, so they go on the frame in slices instead -xlinka
            MainThreadWork.Post("mesh release", godotMesh.Dispose);
        }
        MeshReplaced = null;
        SurfacesRebuilt = null;

        _surfaceArrays?.Dispose();
        _surfaceArrays = null;
        godotMesh = null;
        _loggedNoIndexWarning = false;
        _loggedNoVertexWarning = false;
        _loggedBadIndexError = false;
        _loggedNaNVertexError = false;
        _loggedSurfaceOverflow = false;
    }

    // one surface per drawing triangle submesh, submesh order, empties out, generators number materials this way
    // false when the mesh already holds this data and nothing was sent
    private bool UploadMesh(PhosMesh phosMesh, MeshUploadHint uploadHint)
    {
        if (godotMesh == null) return false;

        // built from this very mesh on the canvas worker GPU buffers and all, only the swap is left for here
        // never shared so it never goes in the digest table -xlinka
        if (Owner is Helio.UI.LocalMeshSource local && local.TakeBuilt() is ArrayMesh built)
        {
            bool sole = ReleaseEntry();
            ReplaceMesh(built, sole);
            _loggedSurfaceOverflow = false;
            return true;
        }

        Span<byte> digest = stackalloc byte[DigestBytes];
        bool hashed = !uploadHint[MeshUploadHint.Flag.Deforming] && TryDigest(phosMesh, uploadHint, digest);
        var key = hashed ? new DigestKey(digest) : default;
        if (hashed && _entry != null && _entry.Key.Equals(key))
            return false;

        if (hashed && _sharedMeshes.TryGetValue(key, out var existing))
        {
            bool alone = ReleaseEntry();
            existing.Users++;
            _entry = existing;
            ReplaceMesh(existing.Mesh, alone);
            return true;
        }

        if (_entry != null)
        {
            if (_entry.Users > 1)
            {
                // shared with other hooks, new data goes into our own mesh
                ReleaseEntry();
                ReplaceMesh(new ArrayMesh(), false);
            }
            else
            {
                // only ours, it changes in place so its old digest is stale
                _sharedMeshes.Remove(_entry.Key);
                _entry = null;
            }
        }

        godotMesh!.ClearSurfaces();
        _subset.Reset(phosMesh.VertexCount);
        bool converted = false;

        int dropped = 0;
        foreach (var submesh in phosMesh.Submeshes)
        {
            if (submesh is not PhosTriangleSubmesh and not PhosPointSubmesh)
            {
                continue;
            }

            if (godotMesh.GetSurfaceCount() >= MaxGodotMeshSurfaces)
            {
                dropped++;
                continue;
            }

            if (submesh is PhosPointSubmesh points)
                UploadPointSubmesh(phosMesh, points);
            else
                UploadTriangleSubmesh(phosMesh, (PhosTriangleSubmesh)submesh, uploadHint, ref converted);
        }

        if (dropped > 0)
        {
            if (!_loggedSurfaceOverflow)
            {
                _loggedSurfaceOverflow = true;
                Lumora.Core.Logging.Logger.Warn($"MeshHook.UploadMesh: '{Owner.Slot?.SlotName?.Value}' has {phosMesh.Submeshes.Count} submeshes but Godot caps a mesh at {MaxGodotMeshSurfaces} surfaces - {dropped} surface(s) past the cap were dropped and will not render. Split the mesh, or batch its materials.");
            }
        }
        else
        {
            // fits again, re-arm the overflow log
            _loggedSurfaceOverflow = false;
        }

        SurfacesRebuilt?.Invoke();

        if (hashed)
        {
            _entry = new SharedMesh { Mesh = godotMesh, Key = key, Users = 1 };
            _sharedMeshes[key] = _entry;
        }
        return true;
    }

    // never changed in place. a hook with new data takes another one, renderers switch via MeshReplaced -xlinka
    private sealed class SharedMesh
    {
        public ArrayMesh Mesh = null!;
        public DigestKey Key;
        public int Users;
    }

    private readonly struct DigestKey : IEquatable<DigestKey>
    {
        private readonly ulong _a, _b, _c, _d;

        public DigestKey(ReadOnlySpan<byte> digest)
        {
            var words = MemoryMarshal.Cast<byte, ulong>(digest);
            _a = words[0];
            _b = words[1];
            _c = words[2];
            _d = words[3];
        }

        public bool Equals(DigestKey other) => _a == other._a && _b == other._b && _c == other._c && _d == other._d;
        public override bool Equals(object? obj) => obj is DigestKey other && Equals(other);
        public override int GetHashCode() => (int)_a;
    }

    private static readonly System.Collections.Generic.Dictionary<DigestKey, SharedMesh> _sharedMeshes = new();
    private SharedMesh? _entry;

    public event Action? MeshReplaced;

    // a mesh instance cuts its material list as surfaces get added so a rebuild leaves surfaces after the first bare,
    // bollocks
    // restore here before the frame draws, the queued apply from NotifyRenderer can land after it -xlinka
    public event Action? SurfacesRebuilt;

    // true when nothing else draws the held mesh
    private bool ReleaseEntry()
    {
        var entry = _entry;
        if (entry == null)
            return true;
        _entry = null;
        if (--entry.Users > 0)
            return false;
        _sharedMeshes.Remove(entry.Key);
        return true;
    }

    private void ReplaceMesh(ArrayMesh mesh, bool disposeOld)
    {
        var old = godotMesh;
        godotMesh = mesh;
        MeshReplaced?.Invoke();
        if (disposeOld && old != null && !ReferenceEquals(old, mesh))
            old.Dispose();
    }

    private const int DigestBytes = 32;
    private const int DigestVertexLimit = 65536;

    [ThreadStatic] private static IncrementalHash? _digest;

    private static bool TryDigest(PhosMesh mesh, MeshUploadHint hint, Span<byte> digest)
    {
        int n = mesh.VertexCount;
        if (n > DigestVertexLimit)
            return false;

        bool normals = mesh.HasNormals && hint[MeshUploadHint.Flag.Normals];
        bool tangents = mesh.HasTangents && hint[MeshUploadHint.Flag.Tangents];
        bool colors = mesh.HasColors && hint[MeshUploadHint.Flag.Colors];
        bool uv0 = mesh.HasUV0s && hint[MeshUploadHint.Flag.UV0];
        bool uv1 = mesh.HasUV1s && hint[MeshUploadHint.Flag.UV1];
        bool uv2 = mesh.RawUV2s.Length > 0 && hint[MeshUploadHint.Flag.UV2];
        bool uv3 = mesh.RawUV3s.Length > 0 && hint[MeshUploadHint.Flag.UV3];

        var h = _digest ??= IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<int> header = stackalloc int[3];
        header[0] = n;
        header[1] = (normals ? 1 : 0) | (tangents ? 2 : 0) | (colors ? 4 : 0) | (uv0 ? 8 : 0) | (uv1 ? 16 : 0)
            | (uv2 ? 32 : 0) | (uv3 ? 64 : 0);
        header[2] = mesh.Submeshes.Count;
        h.AppendData(MemoryMarshal.AsBytes(header));
        h.AppendData(MemoryMarshal.AsBytes(mesh.RawPositions.AsSpan(0, n)));
        if (normals)
            h.AppendData(MemoryMarshal.AsBytes(Prefix(mesh.RawNormals, n)));
        if (tangents)
            h.AppendData(MemoryMarshal.AsBytes(Prefix(mesh.RawTangents, n)));
        if (colors)
            h.AppendData(MemoryMarshal.AsBytes(Prefix(mesh.RawColors, n)));
        if (uv0)
            h.AppendData(MemoryMarshal.AsBytes(Prefix(mesh.RawUV0s, n)));
        if (uv1)
            h.AppendData(MemoryMarshal.AsBytes(Prefix(mesh.RawUV1s, n)));
        if (uv2)
            h.AppendData(MemoryMarshal.AsBytes(Prefix(mesh.RawUV2s, n)));
        if (uv3)
            h.AppendData(MemoryMarshal.AsBytes(Prefix(mesh.RawUV3s, n)));

        Span<int> count = stackalloc int[1];
        foreach (var submesh in mesh.Submeshes)
        {
            // triangle and point submeshes become surfaces but the rest still count, so a submesh changing kind changes the digest
            if (submesh is PhosPointSubmesh points)
            {
                count[0] = -2 - points.IndexCount;
                h.AppendData(MemoryMarshal.AsBytes(count));
                h.AppendData(MemoryMarshal.AsBytes(Prefix(points.RawIndices, points.IndexCount)));
                continue;
            }
            if (submesh is not PhosTriangleSubmesh triangles)
            {
                count[0] = -1;
                h.AppendData(MemoryMarshal.AsBytes(count));
                continue;
            }
            count[0] = triangles.IndexCount;
            h.AppendData(MemoryMarshal.AsBytes(count));
            h.AppendData(MemoryMarshal.AsBytes(Prefix(triangles.RawIndices, triangles.IndexCount)));
        }
        return h.TryGetHashAndReset(digest, out _);
    }

    // first n entries or fewer, a short channel gets padded at upload
    private static ReadOnlySpan<T> Prefix<T>(T[]? array, int n) where T : struct
        => array == null ? ReadOnlySpan<T>.Empty : array.AsSpan(0, System.Math.Min(n, array.Length));

    private void ConvertChannels(PhosMesh phosMesh, MeshUploadHint uploadHint)
    {
        int vertexCount = phosMesh.VertexCount;

        var positions = SurfaceSubset.Scratch(ref _posBuf, vertexCount);
        var rawPositions = phosMesh.RawPositions;
        bool hadBadPosition = false;
        for (int i = 0; i < vertexCount; i++)
        {
            var pos = rawPositions[i];
            // non-finite positions poison the surface AABB and can device-lost the fucking GPU, zero them and log -xlinka
            if (!float.IsFinite(pos.x) || !float.IsFinite(pos.y) || !float.IsFinite(pos.z))
            {
                hadBadPosition = true;
                positions[i] = Vector3.Zero;
                continue;
            }
            positions[i] = new Vector3(pos.x, pos.y, pos.z);
        }
        if (hadBadPosition && !_loggedNaNVertexError)
        {
            _loggedNaNVertexError = true;
            Lumora.Core.Logging.Logger.Error($"MeshHook.UploadTriangleSubmesh: Non-finite vertex positions in mesh on slot '{Owner.Slot?.SlotName?.Value}' - zeroed before upload");
        }

        _hasNormals = phosMesh.HasNormals && uploadHint[MeshUploadHint.Flag.Normals];
        if (_hasNormals)
        {
            var normals = SurfaceSubset.Scratch(ref _normBuf, vertexCount);
            for (int i = 0; i < vertexCount; i++)
            {
                var n = phosMesh.RawNormals[i];
                normals[i] = new Vector3(n.x, n.y, n.z);
            }
        }

        _hasTangents = phosMesh.HasTangents && uploadHint[MeshUploadHint.Flag.Tangents];
        if (_hasTangents)
        {
            var tangents = SurfaceSubset.Scratch(ref _tanBuf, vertexCount * 4);
            for (int i = 0; i < vertexCount; i++)
            {
                var t = phosMesh.RawTangents[i];
                tangents[i * 4 + 0] = t.x;
                tangents[i * 4 + 1] = t.y;
                tangents[i * 4 + 2] = t.z;
                tangents[i * 4 + 3] = t.w;
            }
        }

        _hasColors = phosMesh.HasColors && uploadHint[MeshUploadHint.Flag.Colors];
        if (_hasColors)
        {
            var colors = SurfaceSubset.Scratch(ref _colBuf, vertexCount);
            var rawColors = phosMesh.RawColors;
            for (int i = 0; i < vertexCount; i++)
            {
                // undersized color array falls back to white
                if (i < rawColors.Length)
                {
                    var c = rawColors[i];
                    colors[i] = new Color(c.r, c.g, c.b, c.a);
                }
                else
                {
                    colors[i] = Colors.White;
                }
            }
        }

        _hasUV0 = phosMesh.HasUV0s && uploadHint[MeshUploadHint.Flag.UV0];
        if (_hasUV0)
        {
            var uvs = SurfaceSubset.Scratch(ref _uvBuf, vertexCount);
            for (int i = 0; i < vertexCount; i++)
            {
                var uv = phosMesh.RawUV0s[i];
                uvs[i] = new Vector2(uv.x, uv.y);
            }
        }

        _hasUV1 = phosMesh.HasUV1s && uploadHint[MeshUploadHint.Flag.UV1];
        if (_hasUV1)
        {
            var uvs = SurfaceSubset.Scratch(ref _uv1Buf, vertexCount);
            var raw = phosMesh.RawUV1s;
            for (int i = 0; i < vertexCount; i++)
            {
                var uv = raw[i];
                uvs[i] = new Vector2(uv.x, uv.y);
            }
        }
    }

    // four corners a point for billboard materials to spread, built the same as a loaded meshes points
    private void UploadPointSubmesh(PhosMesh phosMesh, PhosPointSubmesh submesh)
    {
        if (godotMesh == null || submesh.IndexCount <= 0) return;

        var rawIndices = submesh.RawIndices;
        int vertexCount = phosMesh.VertexCount;
        for (int i = 0; i < submesh.IndexCount; i++)
        {
            if ((uint)rawIndices[i] >= (uint)vertexCount)
            {
                if (!_loggedBadIndexError)
                {
                    _loggedBadIndexError = true;
                    Lumora.Core.Logging.Logger.Error($"MeshHook.UploadPointSubmesh: point index {rawIndices[i]} invalid for vertex count {vertexCount} on slot '{Owner.Slot?.SlotName?.Value}' - surface skipped");
                }
                return;
            }
        }

        var arrays = PointQuadSurface.Build(phosMesh, submesh);
        if (arrays == null) return;
        godotMesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, NoBlendShapes, NoLods,
            PointQuadSurface.Format | MeshUVChannels.FormatFor(arrays));
        arrays.Dispose();
    }

    // only the vertices its triangles use go up, see SurfaceSubset
    private void UploadTriangleSubmesh(PhosMesh phosMesh, PhosTriangleSubmesh submesh, MeshUploadHint uploadHint, ref bool converted)
    {
        if (godotMesh == null) return;
        if (submesh.IndexCount <= 0) return;

        int vertexCount = phosMesh.VertexCount;
        if (vertexCount <= 0 || phosMesh.RawPositions == null)
        {
            if (!_loggedNoVertexWarning)
            {
                _loggedNoVertexWarning = true;
                Lumora.Core.Logging.Logger.Warn($"MeshHook.UploadTriangleSubmesh: Skipping surface - no vertex data");
            }
            return;
        }

        var rawIndices = submesh.RawIndices;
        bool hasIndices = rawIndices != null;
        if (hasIndices)
        {
            int maxIndex = -1;
            int minIndex = int.MaxValue;
            for (int i = 0; i < submesh.IndexCount; i++)
            {
                int index = rawIndices![i];
                if (index > maxIndex)
                {
                    maxIndex = index;
                }
                if (index < minIndex)
                {
                    minIndex = index;
                }
            }

            // index past the vertex buffer or negative, wraps to ~4 billion as unsigned, is a Vulkan device-lost at
            // draw time, brilliant -xlinka
            if (maxIndex >= vertexCount || minIndex < 0)
            {
                if (!_loggedBadIndexError)
                {
                    _loggedBadIndexError = true;
                    Lumora.Core.Logging.Logger.Error($"MeshHook.UploadTriangleSubmesh: Index range [{minIndex}, {maxIndex}] invalid for vertex count {vertexCount} on slot '{Owner.Slot?.SlotName?.Value}' - surface skipped");
                }
                return;
            }
        }
        else if ((vertexCount % 3) != 0)
        {
            if (!_loggedNoIndexWarning)
            {
                _loggedNoIndexWarning = true;
                Lumora.Core.Logging.Logger.Warn($"MeshHook.UploadTriangleSubmesh: Skipping surface - no indices and vertex count {vertexCount} is not a multiple of 3");
            }
            return;
        }

        if (!converted)
        {
            ConvertChannels(phosMesh, uploadHint);
            converted = true;
        }

        var arrays = _surfaceArrays ??= new global::Godot.Collections.Array();
        arrays.Clear();
        arrays.Resize((int)Mesh.ArrayType.Max);

        bool part = hasIndices && _subset.Take(rawIndices, submesh.IndexCount);
        if (part)
        {
            var used = _subset.Vertices;
            int n = used.Length;

            var positions = SurfaceSubset.Scratch(ref _partPos, n);
            SurfaceSubset.Gather<Vector3>(_posBuf, used, positions);
            Put(arrays, Mesh.ArrayType.Vertex, Variant.CreateFrom(positions));
            if (_hasNormals)
            {
                var normals = SurfaceSubset.Scratch(ref _partNorm, n);
                SurfaceSubset.Gather<Vector3>(_normBuf, used, normals);
                Put(arrays, Mesh.ArrayType.Normal, Variant.CreateFrom(normals));
            }
            if (_hasTangents)
            {
                var tangents = SurfaceSubset.Scratch(ref _partTan, n * 4);
                SurfaceSubset.Gather4<float>(_tanBuf, used, tangents);
                Put(arrays, Mesh.ArrayType.Tangent, Variant.CreateFrom(tangents));
            }
            if (_hasColors)
            {
                var colors = SurfaceSubset.Scratch(ref _partCol, n);
                SurfaceSubset.Gather<Color>(_colBuf, used, colors);
                Put(arrays, Mesh.ArrayType.Color, Variant.CreateFrom(colors));
            }
            if (_hasUV0)
            {
                var uvs = SurfaceSubset.Scratch(ref _partUV0, n);
                SurfaceSubset.Gather<Vector2>(_uvBuf, used, uvs);
                Put(arrays, Mesh.ArrayType.TexUV, Variant.CreateFrom(uvs));
            }
            if (_hasUV1)
            {
                var uvs = SurfaceSubset.Scratch(ref _partUV1, n);
                SurfaceSubset.Gather<Vector2>(_uv1Buf, used, uvs);
                Put(arrays, Mesh.ArrayType.TexUV2, Variant.CreateFrom(uvs));
            }
            Put(arrays, Mesh.ArrayType.Index, Variant.CreateFrom(_subset.Indices));
        }
        else
        {
            Put(arrays, Mesh.ArrayType.Vertex, Variant.CreateFrom(_posBuf.AsSpan(0, vertexCount)));
            if (_hasNormals)
                Put(arrays, Mesh.ArrayType.Normal, Variant.CreateFrom(_normBuf.AsSpan(0, vertexCount)));
            if (_hasTangents)
                Put(arrays, Mesh.ArrayType.Tangent, Variant.CreateFrom(_tanBuf.AsSpan(0, vertexCount * 4)));
            if (_hasColors)
                Put(arrays, Mesh.ArrayType.Color, Variant.CreateFrom(_colBuf.AsSpan(0, vertexCount)));
            if (_hasUV0)
                Put(arrays, Mesh.ArrayType.TexUV, Variant.CreateFrom(_uvBuf.AsSpan(0, vertexCount)));
            if (_hasUV1)
                Put(arrays, Mesh.ArrayType.TexUV2, Variant.CreateFrom(_uv1Buf.AsSpan(0, vertexCount)));
            if (hasIndices)
            {
                var indices = SurfaceSubset.Scratch(ref _idxBuf, submesh.IndexCount);
                rawIndices!.AsSpan(0, submesh.IndexCount).CopyTo(indices);
                Put(arrays, Mesh.ArrayType.Index, Variant.CreateFrom(indices));
            }
        }

        var uvFormat = MeshUVChannels.Set(arrays, phosMesh, ref _extraUV, part ? _subset.Vertices : default,
            uploadHint[MeshUploadHint.Flag.UV2], uploadHint[MeshUploadHint.Flag.UV3]);
        godotMesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays, NoBlendShapes, NoLods, uvFormat);
        arrays.Clear();
    }

    private static void Put(global::Godot.Collections.Array arrays, Mesh.ArrayType channel, Variant value)
    {
        arrays[(int)channel] = value;
        value.Dispose();
    }

    private static readonly global::Godot.Collections.Array<global::Godot.Collections.Array> NoBlendShapes = new();
    private static readonly global::Godot.Collections.Dictionary NoLods = new();
}

