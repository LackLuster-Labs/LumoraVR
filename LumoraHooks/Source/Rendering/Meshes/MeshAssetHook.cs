// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Godot;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Phos;

namespace Lumora.Godot.Hooks;

// AssetHookRegistry needs this attribute or MeshDataAsset gets a null hook - xlinka
[ImplementableHook(typeof(MeshDataAsset))]
public class MeshAssetHook : AssetHook, IMeshAssetHook
{
    private ArrayMesh _godotMesh = null!;
    private bool _loggedSurfaceOverflow;
    private volatile bool _unloaded;
    private long _uploadSerial;
    private long _appliedSerial;

    // asset load thread writes, main thread reads via IsValid and GodotMesh, so volatile and mutate through
    // _deferGate
    // stays set till the upload applies, a frame later off-main, or IsValid is true over a null GodotMesh -xlinka
    private volatile PhosMesh? _deferredMesh;
    private readonly object _deferGate = new();

    // guarded by _deferGate. one reader builds, the rest use the mesh already there
    private bool _materializing;

    // RenderingServer refuses surface 257 and up, MAX_MESH_SURFACES, with one engine error per surface so stop and
    // log once -xlinka
    private const int MaxGodotMeshSurfaces = 256;

    // main thread, fires after a handed-out mesh is refilled in place, normal during a load
    // every surface past the first stays grey till the renderer reapplies its materials -xlinka
    public event System.Action? SurfacesRebuilt;

    public ArrayMesh GodotMesh
    {
        get
        {
            MaterializeDeferred();
            return _godotMesh;
        }
    }

    // surface index -> submesh index, main thread only
    private int[]? _surfaceSubmeshes;

    // an empty submesh makes no surface so surface and submesh numbers diverge, renderer materials go by submesh -xlinka
    public int SubmeshForSurface(int surface) =>
        _surfaceSubmeshes != null && surface < _surfaceSubmeshes.Length ? _surfaceSubmeshes[surface] : surface;

    // submeshes in the mesh, empty ones too, so a renderer can tell which materials go past the last one - xlinka
    public int SubmeshTotal { get; private set; }

    // a deferred mesh counts, the first reader makes it real and every caller checks this before touching GodotMesh
    public bool IsValid => _godotMesh != null || _deferredMesh != null;

    // every renderer on a shared mesh asks while the first upload is on its way and each copy clears the one mesh,
    // refills it and tells every holder, N renderers cost N times N, fuck that
    // one upload per piece of data. guarded by _deferGate -xlinka
    private PhosMesh? _uploadSource;
    private volatile bool _nothingToUpload;

    // requested but not applied yet, a renderer waiting on this has a real upload coming
    public bool UploadOnItsWay => _uploadSource != null && !_nothingToUpload && _godotMesh == null && !_unloaded;

    private sealed class MeshUpload
    {
        public long Serial;
        public PhosMesh? Source;
        public List<global::Godot.Collections.Array> Surfaces = new();
        public int Dropped;
        public int SubmeshCount;
        public List<int> SurfaceSubmeshes = new();
        // surfaces from a points submesh via PointQuadSurface, these carry a custom channel
        public HashSet<int> PointSurfaces = new();
        // surfaces with an index outside the mesh still draw as before but get no LOD levels, the generator reads
        // through every index unchecked -xlinka
        public HashSet<int>? NoLods;
        public MeshLodSet? Lods;
    }

    public void UploadMesh(PhosMesh mesh)
    {
        if (mesh == null || mesh.VertexCount == 0) return;

        // SkinnedMeshHook builds its own ArrayMesh so hold the data here instead of uploading the geometry twice
        // a plain MeshRenderer or particle system on a skinned provider is legal and works a frame later -xlinka
        if (mesh.HasBoneBindings)
        {
            lock (_deferGate)
            {
                _deferredMesh = mesh;
                // new data supersedes a build in progress, the next reader claims it
                _materializing = false;
            }
            return;
        }

        lock (_deferGate)
        {
            if (ReferenceEquals(_uploadSource, mesh))
                return;
            _uploadSource = mesh;
        }
        _nothingToUpload = !UploadNow(mesh, applyImmediately: false);
    }

    // runs on the readers thread, main for both readers, no CallDeferred round trip, mesh in the same frame -xlinka
    private void MaterializeDeferred()
    {
        if (_deferredMesh == null)
            return;

        PhosMesh? pending;
        lock (_deferGate)
        {
            pending = _deferredMesh;
            if (pending == null || _materializing)
                return;
            _materializing = true;
        }

        if (_unloaded)
            return;

        // nothing renderable came out so no apply will clear the hold
        // drop it here or IsValid stays true for a mesh thats never coming
        if (!UploadNow(pending, applyImmediately: IsMainThread()))
            ClearDeferred(pending);
    }

    // only release the data behind this upload, a newer deferred mesh that landed mid-upload stays for the next reader
    private void ClearDeferred(PhosMesh? source)
    {
        if (source == null) return;
        lock (_deferGate)
        {
            if (!ReferenceEquals(_deferredMesh, source)) return;
            _deferredMesh = null;
            _materializing = false;
        }
    }

    private bool UploadNow(PhosMesh mesh, bool applyImmediately)
    {
        var upload = BuildSurfaces(mesh);
        if (upload == null) return false;

        if (!ShouldBakeLods(mesh))
        {
            if (applyImmediately)
                ApplyUpload(upload);
            else
                Commit(upload);
            return true;
        }

        // bakes go to the variant workers or an imports misses would bake thread-pool wide at frame priority, no
        // thanks
        // upload commits from the pool so the mesh build never runs on a low-priority thread holding renderer locks -xlinka
        string label = DescribeSource();
        string? directory = MeshLodCache.GetDirectory();
        bool main = IsMainThread();
        string? key = main ? null : MeshLodCache.BuildKey(mesh);
        if (key != null && !string.IsNullOrEmpty(directory) && MeshLodCache.TryLoad(directory!, key, upload.Surfaces.Count, out var cached))
        {
            upload.Lods = cached;
            Commit(upload);
            return true;
        }

        var cancel = System.Threading.LazyInitializer.EnsureInitialized(ref _bakeCancel, () => new System.Threading.CancellationTokenSource());
        VariantWorkers.Run("LOD chain of " + label, _ =>
        {
            if (_unloaded)
                return;
            key ??= MeshLodCache.BuildKey(mesh);
            upload.Lods = main && !string.IsNullOrEmpty(directory) && MeshLodCache.TryLoad(directory!, key, upload.Surfaces.Count, out var hit)
                ? hit
                : MeshLodCache.Bake(directory, key, upload.Surfaces, label, upload.NoLods);
        }, urgent: true, cancel.Token).ContinueWith(done =>
        {
            // a bake that threw still shows the mesh, just no LOD levels. workers log it
            _ = done.Exception;
            if (done.IsCanceled)
                ReleaseSurfaces(upload);
            else
                Commit(upload);
        }, System.Threading.Tasks.TaskScheduler.Default);
        return true;
    }

    // cancelled on unload so a queued bake never starts for a dead mesh
    private System.Threading.CancellationTokenSource? _bakeCancel;

    // if a mesh already landed for this asset the surfaces go into it, or holders stay on a mesh nothing updates -xlinka
    private void Commit(MeshUpload upload)
    {
        // android prepares the arrays on workers but uploads them with the frame, like textures - xlinka
        if (!System.OperatingSystem.IsAndroid() && _godotMesh == null && !IsMainThread())
        {
            var built = BuildFresh(upload);
            if (built != null)
            {
                MainThreadWork.Post("mesh adopt " + DescribeSource(), () => AdoptBuilt(upload, built));
                return;
            }
        }
        MainThreadWork.Post("mesh upload " + DescribeSource(), () => ApplyUpload(upload));
    }

    private ArrayMesh? BuildFresh(MeshUpload upload)
    {
        if (_unloaded)
            return null;
        try
        {
            if (MeshSurfacePacker.Ready && BuildPacked(upload) is { } packed)
                return packed;
            var mesh = new ArrayMesh();
            AddSurfaces(mesh, upload);
            return mesh;
        }
        catch (System.Exception ex)
        {
            Lumora.Core.Logging.Logger.Warn($"MeshAssetHook: worker build failed for {DescribeSource()}, building on the main thread: {ex.Message}");
            return null;
        }
    }

    // same surfaces AddSurfaces gives godot, packed and created in one call which allocates the GPU side on the
    // worker instead of queueing for the render thread
    // null for anything the packer doesnt cover, then the regular build runs -xlinka
    private static ArrayMesh? BuildPacked(MeshUpload upload)
    {
        if (upload.PointSurfaces.Count > 0 || upload.Surfaces.Count == 0)
            return null;
        var surfaces = new List<global::Godot.Collections.Dictionary>(upload.Surfaces.Count);
        try
        {
            for (int i = 0; i < upload.Surfaces.Count; i++)
            {
                var arrays = upload.Surfaces[i];
                var s = ReadArrays(arrays);
                if (s == null)
                    return null;
                s.Lods = upload.Lods?.For(i);
                s.Flags = (long)MeshUVChannels.FormatFor(arrays);
                var packed = MeshSurfacePacker.Pack(s);
                if (packed == null)
                    return null;
                surfaces.Add(packed);
            }
            return MeshSurfacePacker.Build(surfaces, null);
        }
        finally
        {
            MeshSurfacePacker.Release(surfaces);
        }
    }

    private static SurfaceArrays? ReadArrays(global::Godot.Collections.Array arrays)
    {
        if (arrays.Count != (int)Mesh.ArrayType.Max)
            return null;
        using var vertex = arrays[(int)Mesh.ArrayType.Vertex];
        using var index = arrays[(int)Mesh.ArrayType.Index];
        using var custom0 = arrays[(int)Mesh.ArrayType.Custom0];
        if (vertex.VariantType != Variant.Type.PackedVector3Array || index.VariantType != Variant.Type.PackedInt32Array
            || custom0.VariantType != Variant.Type.Nil)
            return null;
        using var normal = arrays[(int)Mesh.ArrayType.Normal];
        using var tangent = arrays[(int)Mesh.ArrayType.Tangent];
        using var color = arrays[(int)Mesh.ArrayType.Color];
        using var uv = arrays[(int)Mesh.ArrayType.TexUV];
        using var uv2 = arrays[(int)Mesh.ArrayType.TexUV2];
        using var custom1 = arrays[(int)Mesh.ArrayType.Custom1];
        using var custom2 = arrays[(int)Mesh.ArrayType.Custom2];
        using var custom3 = arrays[(int)Mesh.ArrayType.Custom3];
        using var bones = arrays[(int)Mesh.ArrayType.Bones];
        using var weights = arrays[(int)Mesh.ArrayType.Weights];
        if (!Holds(normal, Variant.Type.PackedVector3Array) || !Holds(tangent, Variant.Type.PackedFloat32Array)
            || !Holds(color, Variant.Type.PackedColorArray) || !Holds(uv, Variant.Type.PackedVector2Array)
            || !Holds(uv2, Variant.Type.PackedVector2Array) || !Holds(custom1, Variant.Type.PackedFloat32Array)
            || custom2.VariantType != Variant.Type.Nil || custom3.VariantType != Variant.Type.Nil
            || !Holds(bones, Variant.Type.PackedInt32Array) || !Holds(weights, Variant.Type.PackedFloat32Array))
            return null;
        var positions = vertex.AsVector3Array();
        var indices = index.AsInt32Array();
        var s = new SurfaceArrays
        {
            Count = positions.Length,
            Vertex = positions,
            Index = indices,
            IndexCount = indices.Length,
            Normal = normal.VariantType == Variant.Type.Nil ? null : normal.AsVector3Array(),
            Tangent = tangent.VariantType == Variant.Type.Nil ? null : tangent.AsFloat32Array(),
            Color = color.VariantType == Variant.Type.Nil ? null : color.AsColorArray(),
            UV = uv.VariantType == Variant.Type.Nil ? null : uv.AsVector2Array(),
            UV2 = uv2.VariantType == Variant.Type.Nil ? null : uv2.AsVector2Array(),
            Custom1 = custom1.VariantType == Variant.Type.Nil ? null : custom1.AsFloat32Array(),
            Bones = bones.VariantType == Variant.Type.Nil ? null : bones.AsInt32Array(),
            Weights = weights.VariantType == Variant.Type.Nil ? null : weights.AsFloat32Array(),
        };
        // sizes godot would refuse go to the regular build, not the packer
        int n = s.Count;
        if (s.Normal != null && s.Normal.Length != n || s.Tangent != null && s.Tangent.Length != n * 4 || s.Color != null && s.Color.Length != n
            || s.UV != null && s.UV.Length != n || s.UV2 != null && s.UV2.Length != n || s.Custom1 != null && s.Custom1.Length != n * 4
            || s.Bones != null && s.Bones.Length != n * 4 || s.Weights != null && s.Weights.Length != n * 4)
            return null;
        return s;
    }

    private static bool Holds(Variant value, Variant.Type type) => value.VariantType == Variant.Type.Nil || value.VariantType == type;

    private void AdoptBuilt(MeshUpload upload, ArrayMesh built)
    {
        if (_unloaded || upload.Serial < _appliedSerial)
        {
            built.Dispose();
            ReleaseSurfaces(upload);
            return;
        }
        if (_godotMesh != null)
        {
            built.Dispose();
            ApplyUpload(upload);
            return;
        }
        _appliedSerial = upload.Serial;
        ClearDeferred(upload.Source);
        _godotMesh = built;
        _surfaceSubmeshes = upload.SurfaceSubmeshes.Count > 0 ? upload.SurfaceSubmeshes.ToArray() : null;
        SubmeshTotal = upload.SubmeshCount;
        ReleaseSurfaces(upload);
        ReportDropped(upload);
    }

    // fucking binding swaps a null arg for a fresh wrapper and holds no ref during the native call so release builds
    // can finalize it mid-add and native reads freed memory, release-only crashes on this worker
    // shared empties and a kept-alive LOD dictionary stop it -xlinka
    private static readonly global::Godot.Collections.Array<global::Godot.Collections.Array> NoBlendShapes = new();
    private static readonly global::Godot.Collections.Dictionary NoLods = new();

    private static void AddSurfaces(ArrayMesh mesh, MeshUpload upload)
    {
        for (int i = 0; i < upload.Surfaces.Count; i++)
        {
            var lods = upload.Lods?.For(i)?.ToGodot();
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, upload.Surfaces[i], NoBlendShapes, lods ?? NoLods,
                (upload.PointSurfaces.Contains(i) ? PointQuadSurface.Format : 0) | MeshUVChannels.FormatFor(upload.Surfaces[i]));
            System.GC.KeepAlive(lods);
            System.GC.KeepAlive(upload.Surfaces[i]);
        }
    }

    // LODs have to be ready when the surfaces are made, rebuilding the ArrayMesh wipes the bloody instance material overrides - xlinka
    // resolve the cached or worker-built LODs before that first build - xlinka
    private bool ShouldBakeLods(PhosMesh mesh)
    {
        if (!MeshLodCache.IsBakeableAsset(asset))
            return false;
        if (!MeshLodCache.IsBakeableGeometry(mesh, out _, out _))
            return false;
        // unindexed fallback surface has no index buffer to reduce
        return mesh.Submeshes.Count > 0;
    }

    private string DescribeSource() =>
        (asset as Asset)?.AssetURL?.ToString() ?? asset?.GetType().Name ?? "mesh";

    private static bool IsMainThread() => OS.GetThreadCallerId() == OS.GetMainThreadId();

    // no RenderingServer calls, safe on any thread
    private MeshUpload? BuildSurfaces(PhosMesh mesh)
    {
        var upload = new MeshUpload
        {
            Serial = System.Threading.Interlocked.Increment(ref _uploadSerial),
            Source = mesh,
            SubmeshCount = mesh.Submeshes.Count,
        };

        var subset = new SurfaceSubset(mesh.VertexCount);
        for (int index = 0; index < mesh.Submeshes.Count; index++)
        {
            var submesh = mesh.Submeshes[index];
            // surfaces draw as triangles and a points submesh fed as triangles draws noise or gets refused
            // so each point goes in as a quad of corners for billboard materials to expand
            if (submesh == null || submesh.IndexCount == 0) continue;
            bool points = submesh.Topology == PhosTopology.Points;
            if (!points && submesh.Topology != PhosTopology.Triangles) continue;

            if (upload.Surfaces.Count >= MaxGodotMeshSurfaces)
            {
                upload.Dropped++;
                continue;
            }

            var arrays = points ? PointQuadSurface.Build(mesh, submesh) : BuildSurfaceArrays(mesh, submesh, subset);
            if (arrays != null)
            {
                if (points)
                    upload.PointSurfaces.Add(upload.Surfaces.Count);
                else if (subset.Outside)
                    (upload.NoLods ??= new()).Add(upload.Surfaces.Count);
                upload.Surfaces.Add(arrays);
                upload.SurfaceSubmeshes.Add(index);
            }
        }

        if (mesh.Submeshes.Count == 0 && mesh.VertexCount > 0)
        {
            if ((mesh.VertexCount % 3) != 0)
            {
                Lumora.Core.Logging.Logger.Warn($"MeshAssetHook.UploadMesh: Skipping surface - no indices and vertex count {mesh.VertexCount} is not a multiple of 3");
                return null;
            }

            var arrays = BuildSurfaceArraysNoIndices(mesh);
            if (arrays != null)
                upload.Surfaces.Add(arrays);
        }

        return upload;
    }

    private void ApplyUpload(MeshUpload upload)
    {
        if (_unloaded) { ReleaseSurfaces(upload); return; }

        if (upload.Serial < _appliedSerial) { ReleaseSurfaces(upload); return; }
        _appliedSerial = upload.Serial;

        // past every early return so the surfaces below land this call
        // earliest point the hold can drop without a valid-but-null gap
        ClearDeferred(upload.Source);

        bool refilled = _godotMesh != null;
        if (!refilled)
        {
            _godotMesh = new ArrayMesh();
        }
        else
        {
            _godotMesh.ClearSurfaces();
        }

        AddSurfaces(_godotMesh, upload);
        _surfaceSubmeshes = upload.SurfaceSubmeshes.Count > 0 ? upload.SurfaceSubmeshes.ToArray() : null;
        SubmeshTotal = upload.SubmeshCount;

        // the surface has its own copy now, staging arrays hold native storage that otherwise waits for a finalizer -xlinka
        ReleaseSurfaces(upload);
        ReportDropped(upload);
        if (refilled)
            SurfacesRebuilt?.Invoke();
    }

    private void ReportDropped(MeshUpload upload)
    {
        if (upload.Dropped > 0)
        {
            if (!_loggedSurfaceOverflow)
            {
                _loggedSurfaceOverflow = true;
                Lumora.Core.Logging.Logger.Warn($"MeshAssetHook.UploadMesh: mesh has {upload.SubmeshCount} submeshes but Godot caps a mesh at {MaxGodotMeshSurfaces} surfaces - {upload.Dropped} surface(s) past the cap were dropped and will not render.");
            }
        }
        else
        {
            _loggedSurfaceOverflow = false;
        }
    }

    private static void ReleaseSurfaces(MeshUpload upload)
    {
        for (int i = 0; i < upload.Surfaces.Count; i++)
            upload.Surfaces[i].Dispose();
        upload.Surfaces.Clear();
    }

    private global::Godot.Collections.Array BuildSurfaceArrays(PhosMesh mesh, PhosSubmesh submesh, SurfaceSubset subset)
    {
        var arrays = new global::Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);

        bool part = subset.Take(submesh.RawIndices, submesh.IndexCount);
        System.Span<int> used = part ? subset.Vertices : System.Span<int>.Empty;
        int vertexCount = part ? used.Length : mesh.VertexCount;

        var rawPositions = mesh.RawPositions;
        if (rawPositions != null && rawPositions.Length > 0)
        {
            var positions = new Vector3[vertexCount];
            for (int k = 0; k < vertexCount; k++)
            {
                var pos = rawPositions[part ? used[k] : k];
                positions[k] = new Vector3(pos.x, pos.y, pos.z);
            }
            arrays[(int)Mesh.ArrayType.Vertex] = positions;
        }

        var rawNormals = mesh.RawNormals;
        if (rawNormals != null && rawNormals.Length > 0)
        {
            var normals = new Vector3[vertexCount];
            for (int k = 0; k < vertexCount; k++)
            {
                var normal = rawNormals[part ? used[k] : k];
                normals[k] = new Vector3(normal.x, normal.y, normal.z);
            }
            arrays[(int)Mesh.ArrayType.Normal] = normals;
        }

        var rawTangents = mesh.RawTangents;
        if (rawTangents != null && rawTangents.Length > 0)
        {
            var tangents = new float[vertexCount * 4];
            for (int k = 0; k < vertexCount; k++)
            {
                var t = rawTangents[part ? used[k] : k];
                tangents[k * 4] = t.x;
                tangents[k * 4 + 1] = t.y;
                tangents[k * 4 + 2] = t.z;
                tangents[k * 4 + 3] = t.w;
            }
            arrays[(int)Mesh.ArrayType.Tangent] = tangents;
        }

        var rawUV0 = mesh.RawUV0s;
        if (rawUV0 != null && rawUV0.Length > 0)
        {
            var uvs = new Vector2[vertexCount];
            for (int k = 0; k < vertexCount; k++)
            {
                var uv = rawUV0[part ? used[k] : k];
                uvs[k] = new Vector2(uv.x, uv.y);
            }
            arrays[(int)Mesh.ArrayType.TexUV] = uvs;
        }

        var rawUV1 = mesh.RawUV1s;
        if (rawUV1 != null && rawUV1.Length > 0)
        {
            var uvs = new Vector2[vertexCount];
            for (int k = 0; k < vertexCount; k++)
            {
                var uv = rawUV1[part ? used[k] : k];
                uvs[k] = new Vector2(uv.x, uv.y);
            }
            arrays[(int)Mesh.ArrayType.TexUV2] = uvs;
        }

        float[]? extraUV = null;
        MeshUVChannels.Set(arrays, mesh, ref extraUV, used);

        var rawColors = mesh.RawColors;
        if (rawColors != null && rawColors.Length > 0)
        {
            var colors = new Color[vertexCount];
            for (int k = 0; k < vertexCount; k++)
            {
                var c = rawColors[part ? used[k] : k];
                colors[k] = new Color(c.r, c.g, c.b, c.a);
            }
            arrays[(int)Mesh.ArrayType.Color] = colors;
        }

        // Godot wants 4 influences per vertex, int and float arrays both vertexCount*4. skeleton and Skin get built
        // renderer side from the assets bone table -xlinka
        if (mesh.HasBoneBindings)
        {
            var bindings = mesh.RawBoneBindings;
            if (bindings != null && bindings.Length >= mesh.VertexCount)
            {
                var bones = new int[vertexCount * 4];
                var weights = new float[vertexCount * 4];
                for (int k = 0; k < vertexCount; k++)
                {
                    var b = bindings[part ? used[k] : k];
                    bones[k * 4 + 0] = (int)b.boneIndices.x;
                    bones[k * 4 + 1] = (int)b.boneIndices.y;
                    bones[k * 4 + 2] = (int)b.boneIndices.z;
                    bones[k * 4 + 3] = (int)b.boneIndices.w;
                    weights[k * 4 + 0] = b.boneWeights.x;
                    weights[k * 4 + 1] = b.boneWeights.y;
                    weights[k * 4 + 2] = b.boneWeights.z;
                    weights[k * 4 + 3] = b.boneWeights.w;
                }
                arrays[(int)Mesh.ArrayType.Bones] = bones;
                arrays[(int)Mesh.ArrayType.Weights] = weights;
            }
        }

        var rawIndices = submesh.RawIndices;
        if (part)
        {
            arrays[(int)Mesh.ArrayType.Index] = Variant.CreateFrom(subset.Indices);
        }
        else if (rawIndices != null && rawIndices.Length > 0)
        {
            var indices = new int[submesh.IndexCount];
            System.Array.Copy(rawIndices, indices, submesh.IndexCount);
            arrays[(int)Mesh.ArrayType.Index] = indices;
        }

        return arrays;
    }

    private global::Godot.Collections.Array? BuildSurfaceArraysNoIndices(PhosMesh mesh)
    {
        var arrays = new global::Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);

        int vertexCount = mesh.VertexCount;

        var rawPositions = mesh.RawPositions;
        if (rawPositions == null || rawPositions.Length == 0) return null;

        var positions = new Vector3[vertexCount];
        for (int i = 0; i < vertexCount; i++)
        {
            var pos = rawPositions[i];
            positions[i] = new Vector3(pos.x, pos.y, pos.z);
        }
        arrays[(int)Mesh.ArrayType.Vertex] = positions;

        var rawNormals = mesh.RawNormals;
        if (rawNormals != null && rawNormals.Length > 0)
        {
            var normals = new Vector3[vertexCount];
            for (int i = 0; i < vertexCount; i++)
            {
                var normal = rawNormals[i];
                normals[i] = new Vector3(normal.x, normal.y, normal.z);
            }
            arrays[(int)Mesh.ArrayType.Normal] = normals;
        }

        var rawUV0 = mesh.RawUV0s;
        if (rawUV0 != null && rawUV0.Length > 0)
        {
            var uvs = new Vector2[vertexCount];
            for (int i = 0; i < vertexCount; i++)
            {
                var uv = rawUV0[i];
                uvs[i] = new Vector2(uv.x, uv.y);
            }
            arrays[(int)Mesh.ArrayType.TexUV] = uvs;
        }

        var rawUV1 = mesh.RawUV1s;
        if (rawUV1.Length >= vertexCount)
        {
            var uvs = new Vector2[vertexCount];
            for (int i = 0; i < vertexCount; i++)
                uvs[i] = new Vector2(rawUV1[i].x, rawUV1[i].y);
            arrays[(int)Mesh.ArrayType.TexUV2] = uvs;
        }
        float[]? extraUV = null;
        MeshUVChannels.Set(arrays, mesh, ref extraUV);
        return arrays;
    }

    public override void Unload()
    {
        // a running bake still posts its apply, this flag stops it resurrecting a mesh for an unloaded asset
        _unloaded = true;
        SurfacesRebuilt = null;
        System.Threading.Interlocked.Exchange(ref _bakeCancel, null)?.Cancel();
        lock (_deferGate)
        {
            _deferredMesh = null;
            _materializing = false;
            _uploadSource = null;
        }
        if (_godotMesh != null)
        {
            var mesh = _godotMesh;
            _godotMesh = null!;
            if (System.OperatingSystem.IsAndroid() && !IsMainThread())
                MainThreadWork.Post("mesh release", mesh.Dispose);
            else
                mesh.Dispose();
        }
    }
}
