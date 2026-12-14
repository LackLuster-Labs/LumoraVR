// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Lumora.Core.Components.Meshes;

// quads face local -Z before rotation
// attribute lists line up with Positions, missing entries take the defaults and sizes have to be nonzero
[ComponentCategory("Assets/Meshes")]
public class QuadArrayMesh : ProceduralMesh
{
    // quad centres, local space
    [OldName("Points")]
    public readonly SyncFieldList<float3> Positions;

    // width and height, nothing past its end
    public readonly SyncFieldList<float2> Sizes;

    public readonly SyncFieldList<floatQ> Rotations;

    // white past its end, an empty list leaves the mesh without colours
    public readonly SyncFieldList<color> Colors;

    // xy the middle of the part of the picture a quad shows, zw that parts width and height, the whole picture past
    // its end
    public readonly SyncFieldList<float4> UVs;

    private static readonly float4 WholePicture = new(0.5f, 0.5f, 1f, 1f);

    private float3[] _points = System.Array.Empty<float3>();
    private float2[] _sizes = System.Array.Empty<float2>();
    private floatQ[] _rotations = System.Array.Empty<floatQ>();
    private color[] _colors = System.Array.Empty<color>();
    private float4[] _uvs = System.Array.Empty<float4>();
    private int _count;
    private int _sizeCount;
    private int _rotationCount;
    private int _colorCount;
    private int _uvCount;

    private PhosTriangleSubmesh? _submesh;
    private PhosQuad? _quad;
    private int _builtQuads = -1;
    private bool _builtColors;

    public QuadArrayMesh()
    {
        Positions = new SyncFieldList<float3>(this);
        Sizes = new SyncFieldList<float2>(this);
        Rotations = new SyncFieldList<floatQ>(this);
        Colors = new SyncFieldList<color>(this);
        UVs = new SyncFieldList<float4>(this);
    }

    public override void OnAwake()
    {
        base.OnAwake();
        // each watch lives on through the list events it hangs off
        new MeshListWatch<float3>(Positions, MeshChanged);
        new MeshListWatch<float2>(Sizes, MeshChanged);
        new MeshListWatch<floatQ>(Rotations, MeshChanged);
        new MeshListWatch<color>(Colors, MeshChanged);
        new MeshListWatch<float4>(UVs, MeshChanged);
    }

    protected override bool BuildsOffThread => true;

    protected override void PrepareAssetUpdateData()
    {
        _count = MeshListWatch<float3>.Copy(Positions, ref _points);
        _sizeCount = MeshListWatch<float2>.Copy(Sizes, ref _sizes);
        _rotationCount = MeshListWatch<floatQ>.Copy(Rotations, ref _rotations);
        _colorCount = MeshListWatch<color>.Copy(Colors, ref _colors);
        _uvCount = MeshListWatch<float4>.Copy(UVs, ref _uvs);
    }

    protected override void UpdateMeshData(PhosMesh mesh)
    {
        int count = _count;
        bool colors = _colorCount > 0;
        if (_submesh == null || count != _builtQuads || colors != _builtColors)
        {
            mesh.Clear();
            mesh.HasNormals = true;
            mesh.HasTangents = true;
            mesh.HasColors = colors;
            mesh.SetHasUV(0, true);
            mesh.IncreaseVertexCount(count * PhosQuad.TOTAL_VERTICES);
            _submesh = new PhosTriangleSubmesh(mesh);
            mesh.Submeshes.Add(_submesh);
            _submesh.SetCount(count * PhosQuad.TOTAL_TRIANGLES);
            for (int i = 0; i < count; i++)
            {
                int v = i * PhosQuad.TOTAL_VERTICES;
                _submesh.SetQuadAsTriangles(v, v + 1, v + 2, v + 3, i * 2, i * 2 + 1);
            }
            _quad = count > 0 ? new PhosQuad(mesh.GetVertex(0)) : null;
            _builtQuads = count;
            _builtColors = colors;
        }
        if (_quad == null)
            return;

        var quad = _quad;
        quad.Color = null;
        for (int i = 0; i < count; i++)
        {
            quad.Position = Finite(_points[i]);
            quad.Rotation = i < _rotationCount ? Unit(_rotations[i]) : floatQ.Identity;
            quad.Size = i < _sizeCount ? Finite(_sizes[i]) : float2.Zero;
            var uv = i < _uvCount ? _uvs[i] : WholePicture;
            quad.UVScale = new float2(uv.z, uv.w);
            quad.UVOffset = new float2(uv.x - uv.z * 0.5f, uv.y - uv.w * 0.5f);
            if (colors)
                quad.Color = i < _colorCount ? _colors[i] : color.White;
            quad.UpdateUnsafe(i * PhosQuad.TOTAL_VERTICES);
        }
    }

    private static float3 Finite(float3 v)
        => new(float.IsFinite(v.x) ? v.x : 0f, float.IsFinite(v.y) ? v.y : 0f, float.IsFinite(v.z) ? v.z : 0f);

    private static float2 Finite(float2 v) => new(float.IsFinite(v.x) ? v.x : 0f, float.IsFinite(v.y) ? v.y : 0f);

    // a fresh list entry holds all zeros, which would fold its quad to a point
    internal static floatQ Unit(floatQ q)
    {
        float length = q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w;
        if (!(length > 1e-12f) || !float.IsFinite(length))
            return floatQ.Identity;
        return MathF.Abs(length - 1f) < 1e-5f ? q : q.Normalized;
    }

    protected override void ClearMeshData()
    {
        _submesh = null;
        _quad = null;
        _builtQuads = -1;
    }
}
