// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using System.Threading.Tasks;
using Lumora.Core;
using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Lumora.Core.Assets;

public class MeshDataAsset : ImplementableAsset<IMeshAssetHook>
{
    private PhosMesh _meshData = null!;
    private BoundingBox _bounds;
    private bool _keepReadable;

    public PhosMesh MeshData => _meshData;

    public BoundingBox Bounds => _bounds;

    public int VertexCount => _meshData?.VertexCount ?? 0;

    public int BoneCount => _meshData?.BoneCount ?? 0;

    public string? GetBoneName(int index) =>
        (_meshData != null && index >= 0 && index < _meshData.BoneCount) ? _meshData.GetBoneName(index) : null;

    public Lumora.Core.Math.float4x4 GetBoneBindPose(int index) =>
        (_meshData != null && index >= 0 && index < _meshData.BoneCount) ? _meshData.GetBoneBindPose(index) : Lumora.Core.Math.float4x4.Identity;

    public int BlendShapeCount => _meshData?.BlendShapeCount ?? 0;

    public string? GetBlendShapeName(int index) =>
        (_meshData != null && index >= 0 && index < _meshData.BlendShapeCount) ? _meshData.BlendShapes[index].Name : null;

    public int BlendShapeIndex(string name) => _meshData?.BlendShapeIndex(name) ?? -1;

    public int TriangleCount
    {
        get
        {
            if (_meshData == null || _meshData.Submeshes.Count == 0) return 0;
            int total = 0;
            foreach (var submesh in _meshData.Submeshes)
            {
                total += submesh.IndexCount / 3;
            }
            return total;
        }
    }

    public bool KeepReadable
    {
        get => _keepReadable;
        set => _keepReadable = value;
    }

    // formats that build a full Assimp scene, everything else decodes as a buffer and skips the gate
    private static readonly string[] SceneFormats =
    {
        ".fbx", ".dae", ".blend", ".3ds", ".ase", ".x", ".gltf", ".glb", ".vrm", ".lwo", ".lws", ".ms3d",
    };

    // an avatar's fifty meshes all decoded at once on the pool, beside its pictures, and the frame paid for the cores
    // as many at a time as pictures get, see TextureAsset.DeliveryTurns -xlinka
    private static readonly System.Threading.SemaphoreSlim BufferTurns = new(
        Engine.UseConstrainedResources ? 2 : System.Math.Clamp(Environment.ProcessorCount / 2, 2, 6));

    private static bool NeedsSourceParseGate(string ext)
    {
        foreach (var format in SceneFormats)
        {
            if (ext.Equals(format, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    protected override async Task LoadSelf()
    {
        var bytes = await AssetManager.RequestGather(AssetURL).ConfigureAwait(false);
        if (bytes == null || bytes.Length == 0)
        {
            FailLoad($"No mesh data gathered for {AssetURL}");
            return;
        }

        var descriptor = TargetVariant as MeshVariantDescriptor ?? MeshVariantDescriptor.Default;
        string ext = Sniff(ResolveExtension(AssetURL), bytes);

        // off-thread hop is unconditional, this runs on whatever thread finished the gather, maybe the world loop
        // gate only scene formats. .obj, .stl, .lmesh are buffer walks and gating them queues props behind one bloody FBX -xlinka
        PhosMesh? mesh;
        if (!NeedsSourceParseGate(ext))
        {
            await BufferTurns.WaitAsync().ConfigureAwait(false);
            try
            {
                mesh = await DecodeOffThread(() => MeshDecoder.Decode(bytes, ext, descriptor.MeshIndex)).ConfigureAwait(false);
            }
            finally
            {
                BufferTurns.Release();
            }
        }
        else
        {
            await Lumora.Core.Assets.AssetManager.SourceParseGate.WaitAsync().ConfigureAwait(false);
            try
            {
                mesh = await DecodeOffThread(() => MeshDecoder.Decode(bytes, ext, descriptor.MeshIndex)).ConfigureAwait(false);
            }
            finally
            {
                Lumora.Core.Assets.AssetManager.SourceParseGate.Release();
            }
        }

        if (mesh == null)
        {
            FailLoad($"Failed to decode mesh {AssetURL}");
            return;
        }

        if (System.Math.Abs(descriptor.ImportScale - 1.0f) > 0.0001f)
        {
            MeshDecoder.ScaleMesh(mesh, descriptor.ImportScale);
        }

        if (descriptor.WireframeBarycentrics)
            PhosBarycentrics.Bake(mesh);

        _keepReadable = descriptor.KeepReadable;
        mesh.CompactBlendShapes();
        SetMeshData(mesh);
    }

    // local:// URIs have no extension so the format comes from the asset record. file://, cdn:// use the URL's own -xlinka
    private static string ResolveExtension(Uri url)
    {
        if (url.Scheme == "local")
        {
            var extension = Engine.Current?.LocalDB?.GetExtension(url.OriginalString);
            if (!string.IsNullOrEmpty(extension))
                return extension!;
        }
        return Path.GetExtension(url.IsFile ? url.LocalPath : url.AbsolutePath) ?? "";
    }

    // bytes with a signature beat whatever they were filed under. a cloud part listed with no extension gets filed as
    // .bin and every bloody load of it fails with a perfectly good mesh sat in the file
    private static string Sniff(string ext, byte[] data) => MeshDecoder.FormatOf(data) ?? ext;

    public void SetMeshData(PhosMesh mesh)
    {
        _meshData = mesh;
        _bounds = mesh?.CalculateBoundingBox() ?? new BoundingBox();
        Version++;

        if (Hook != null && mesh != null)
        {
            Hook.UploadMesh(mesh);
        }
    }

    public void SetBounds(BoundingBox bounds)
    {
        _bounds = bounds;
    }

    public void RecalculateBounds()
    {
        if (_meshData != null)
        {
            _bounds = _meshData.CalculateBoundingBox();
        }
    }

    public static MeshDataAsset FromPhosMesh(PhosMesh mesh)
    {
        var asset = new MeshDataAsset();
        asset.InitializeDynamic();
        asset.SetMeshData(mesh);
        return asset;
    }

    public override void Unload()
    {
        if (!_keepReadable)
        {
            _meshData?.Clear();
        }
        _meshData = null!;
        _bounds = new BoundingBox();
        base.Unload();
    }
}
