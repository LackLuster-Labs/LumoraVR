// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Lumora.Core.Components.Meshes;

// attribute lists line up with Positions, missing entries take the defaults
// a box only shows with a nonzero size
[ComponentCategory("Assets/Meshes")]
public class BoxArrayMesh : ProceduralMesh
{
    // box centres, local space
    [OldName("Points")]
    public readonly SyncFieldList<float3> Positions;

    // nothing past its end
    public readonly SyncFieldList<float3> Sizes;

    public readonly SyncFieldList<floatQ> Rotations;

    // white past its end, an empty list leaves the mesh without colours
    public readonly SyncFieldList<color> Colors;

    // per box like BoxMesh UVScale, one past its end
    public readonly SyncFieldList<float3> UVScales;

    private float3[] _points = System.Array.Empty<float3>();
    private float3[] _sizes = System.Array.Empty<float3>();
    private floatQ[] _rotations = System.Array.Empty<floatQ>();
    private color[] _colors = System.Array.Empty<color>();
    private float3[] _uvScales = System.Array.Empty<float3>();
    private int _count;
    private int _sizeCount;
    private int _rotationCount;
    private int _colorCount;
    private int _uvCount;

    private PhosTriangleSubmesh? _submesh;
    private int _builtBoxes = -1;
    private bool _builtColors;

    public BoxArrayMesh()
    {
        Positions = new SyncFieldList<float3>(this);
        Sizes = new SyncFieldList<float3>(this);
        Rotations = new SyncFieldList<floatQ>(this);
        Colors = new SyncFieldList<color>(this);
        UVScales = new SyncFieldList<float3>(this);
    }

    public override void OnAwake()
    {
        base.OnAwake();
        // each watch lives on through the list events it hangs off
        new MeshListWatch<float3>(Positions, MeshChanged);
        new MeshListWatch<float3>(Sizes, MeshChanged);
        new MeshListWatch<floatQ>(Rotations, MeshChanged);
        new MeshListWatch<color>(Colors, MeshChanged);
        new MeshListWatch<float3>(UVScales, MeshChanged);
    }

    protected override bool BuildsOffThread => true;

    protected override void PrepareAssetUpdateData()
    {
        _count = MeshListWatch<float3>.Copy(Positions, ref _points);
        _sizeCount = MeshListWatch<float3>.Copy(Sizes, ref _sizes);
        _rotationCount = MeshListWatch<floatQ>.Copy(Rotations, ref _rotations);
        _colorCount = MeshListWatch<color>.Copy(Colors, ref _colors);
        _uvCount = MeshListWatch<float3>.Copy(UVScales, ref _uvScales);
    }

    protected override void UpdateMeshData(PhosMesh mesh)
    {
        int count = _count;
        bool colors = _colorCount > 0;
        if (_submesh == null || count != _builtBoxes || colors != _builtColors)
        {
            mesh.Clear();
            mesh.HasNormals = true;
            mesh.HasTangents = true;
            mesh.HasColors = colors;
            mesh.SetHasUV(0, true);
            mesh.IncreaseVertexCount(count * PhosBox.TOTAL_VERTICES);
            _submesh = new PhosTriangleSubmesh(mesh);
            mesh.Submeshes.Add(_submesh);
            _submesh.SetCount(count * PhosBox.TOTAL_TRIANGLES);
            for (int i = 0; i < count; i++)
                PhosBox.ConnectTrianglesUnsafe(i * PhosBox.TOTAL_VERTICES, i * PhosBox.TOTAL_TRIANGLES, _submesh);
            _builtBoxes = count;
            _builtColors = colors;
        }

        for (int i = 0; i < count; i++)
        {
            float3 size = i < _sizeCount ? Finite(_sizes[i]) : float3.Zero;
            float3 uvScale = i < _uvCount ? Finite(_uvScales[i]) : float3.One;
            floatQ rotation = i < _rotationCount ? QuadArrayMesh.Unit(_rotations[i]) : floatQ.Identity;
            color? tint = colors ? i < _colorCount ? _colors[i] : color.White : null;
            PhosBox.UpdateBoxVertices(mesh, i * PhosBox.TOTAL_VERTICES, size, uvScale, Finite(_points[i]), rotation, tint);
        }
    }

    private static float3 Finite(float3 v)
        => new(float.IsFinite(v.x) ? v.x : 0f, float.IsFinite(v.y) ? v.y : 0f, float.IsFinite(v.z) ? v.z : 0f);

    protected override void ClearMeshData()
    {
        _submesh = null;
        _builtBoxes = -1;
    }
}
