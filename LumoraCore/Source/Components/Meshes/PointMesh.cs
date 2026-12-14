// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Lumora.Core.Components.Meshes;

// requires a billboard material with width/height/roll in normals and UV centre/size in uv0/uv1
// short attribute lists fall back by point index - xlinka
[ComponentCategory("Assets/Meshes")]
public class PointMesh : ProceduralMesh
{
    [OldName("Points")]
    public readonly SyncFieldList<float3> Positions;

    // nothing past its end, both lists empty leaves the mesh without normals
    public readonly SyncFieldList<float2> Sizes;

    // roll in radians, nothing past its end
    public readonly SyncFieldList<float> Rotations;

    // white past its end, an empty list leaves the mesh without colours
    public readonly SyncFieldList<color> Colors;

    // xy the middle of the part of the picture a point shows, zw that parts size, the whole picture past its end. an
    // empty list leaves the mesh without uvs
    public readonly SyncFieldList<float4> UVs;

    // draws nearest SortOrigin first
    [OldName("Sort")]
    public readonly Sync<bool> DepthSort;

    [OldName("SortPoint")]
    public readonly Sync<float3> SortOrigin;

    private static readonly float4 WholePicture = new(0.5f, 0.5f, 1f, 1f);

    private float3[] _points = System.Array.Empty<float3>();
    private float2[] _sizes = System.Array.Empty<float2>();
    private float[] _rotations = System.Array.Empty<float>();
    private color[] _colors = System.Array.Empty<color>();
    private float4[] _uvs = System.Array.Empty<float4>();
    private int _count;
    private int _sizeCount;
    private int _rotationCount;
    private int _colorCount;
    private int _uvCount;
    private bool _sort;
    private float3 _sortPoint;

    private float[] _distances = System.Array.Empty<float>();
    private readonly IComparer<int> _nearer;

    private PhosPointSubmesh? _submesh;
    private int _builtPoints = -1;
    private int _builtChannels = -1;

    public PointMesh()
    {
        Positions = new SyncFieldList<float3>(this);
        Sizes = new SyncFieldList<float2>(this);
        Rotations = new SyncFieldList<float>(this);
        Colors = new SyncFieldList<color>(this);
        UVs = new SyncFieldList<float4>(this);
        DepthSort = new Sync<bool>(this, false);
        SortOrigin = new Sync<float3>(this, float3.Zero);
        _nearer = Comparer<int>.Create((a, b) => _distances[a].CompareTo(_distances[b]));
    }

    public override void OnAwake()
    {
        base.OnAwake();
        // each watch lives on through the list events it hangs off
        new MeshListWatch<float3>(Positions, MeshChanged);
        new MeshListWatch<float2>(Sizes, MeshChanged);
        new MeshListWatch<float>(Rotations, MeshChanged);
        new MeshListWatch<color>(Colors, MeshChanged);
        new MeshListWatch<float4>(UVs, MeshChanged);
        SubscribeToChanges(DepthSort);
        SubscribeToChanges(SortOrigin);
    }

    protected override bool BuildsOffThread => true;

    protected override void PrepareAssetUpdateData()
    {
        _count = MeshListWatch<float3>.Copy(Positions, ref _points);
        _sizeCount = MeshListWatch<float2>.Copy(Sizes, ref _sizes);
        _rotationCount = MeshListWatch<float>.Copy(Rotations, ref _rotations);
        _colorCount = MeshListWatch<color>.Copy(Colors, ref _colors);
        _uvCount = MeshListWatch<float4>.Copy(UVs, ref _uvs);
        _sort = DepthSort.Value;
        _sortPoint = SortOrigin.Value;
    }

    protected override void UpdateMeshData(PhosMesh mesh)
    {
        int count = _count;
        bool normals = _sizeCount > 0 || _rotationCount > 0;
        bool colors = _colorCount > 0;
        bool uvs = _uvCount > 0;
        int channels = (normals ? 1 : 0) | (colors ? 2 : 0) | (uvs ? 4 : 0);
        if (_submesh == null || count != _builtPoints || channels != _builtChannels)
        {
            mesh.Clear();
            mesh.HasNormals = normals;
            mesh.HasColors = colors;
            if (uvs)
            {
                mesh.SetHasUV(0, true);
                mesh.SetHasUV(1, true);
            }
            mesh.IncreaseVertexCount(count);
            _submesh = new PhosPointSubmesh(mesh);
            mesh.Submeshes.Add(_submesh);
            _builtPoints = count;
            _builtChannels = channels;
        }
        var submesh = _submesh;
        // a sort leaves the order shuffled, start every build from 0, 1, 2...
        submesh.Clear();
        submesh.SetCountAndSequence(count);

        var positions = mesh.RawPositions;
        for (int i = 0; i < count; i++)
        {
            positions[i] = Finite(_points[i]);
            if (normals)
            {
                var size = i < _sizeCount ? _sizes[i] : float2.Zero;
                float roll = i < _rotationCount ? _rotations[i] : 0f;
                mesh.RawNormals[i] = Finite(new float3(size.x, size.y, roll));
            }
            if (colors)
                mesh.RawColors[i] = i < _colorCount ? _colors[i] : color.White;
            if (uvs)
            {
                var uv = i < _uvCount ? _uvs[i] : WholePicture;
                mesh.RawUV0s[i] = new float2(uv.x, uv.y);
                mesh.RawUV1s[i] = new float2(uv.z, uv.w);
            }
        }

        if (_sort && count > 1)
        {
            if (_distances.Length < count)
                _distances = new float[System.Math.Max(count, _distances.Length * 2)];
            for (int i = 0; i < count; i++)
                _distances[i] = (positions[i] - _sortPoint).Length;
            System.Array.Sort(submesh.RawIndices, 0, count, _nearer);
        }
    }

    private static float3 Finite(float3 v)
        => new(float.IsFinite(v.x) ? v.x : 0f, float.IsFinite(v.y) ? v.y : 0f, float.IsFinite(v.z) ? v.z : 0f);

    protected override void ClearMeshData()
    {
        _submesh = null;
        _builtPoints = -1;
        _builtChannels = -1;
    }
}
