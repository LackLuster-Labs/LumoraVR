// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Core.Phos;
using Lumora.Script;

namespace Lumora.Core.Components.Meshes;

// floor at y = 0, slope rises from -Z to a wall at +Z. UVs in metres so a texture keeps its size at any ramp size
[ComponentCategory("Assets/Procedural Meshes")]
public class RampMesh : ProceduralMesh
{
    private const int VertexCount = 18;
    private const int TriangleCount = 8;

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Length;

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Height;

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Width;

    public readonly Sync<float2> UVScale;

    private PhosTriangleSubmesh? _submesh;
    private int _firstVertex;
    private float _length;
    private float _height;
    private float _width;
    private float2 _uvScale;

    public RampMesh()
    {
        Length = new Sync<float>(this, 2f);
        Height = new Sync<float>(this, 1f);
        Width = new Sync<float>(this, 0.5f);
        UVScale = new Sync<float2>(this, float2.One);
    }

    public override void OnAwake()
    {
        base.OnAwake();
        SubscribeToChanges(Length);
        SubscribeToChanges(Height);
        SubscribeToChanges(Width);
        SubscribeToChanges(UVScale);
    }

    protected override bool BuildsOffThread => true;

    protected override void PrepareAssetUpdateData()
    {
        _length = Measure(Length.Value);
        _height = Measure(Height.Value);
        _width = Measure(Width.Value);
        _uvScale = UVScale.Value;
    }

    private static float Measure(float value) => float.IsFinite(value) ? System.MathF.Max(0f, value) : 0f;

    protected override void UpdateMeshData(PhosMesh mesh)
    {
        bool setup = _submesh == null;
        if (setup)
        {
            mesh.HasNormals = true;
            mesh.HasTangents = true;
            mesh.HasUV0s = true;
            _firstVertex = mesh.VertexCount;
            mesh.IncreaseVertexCount(VertexCount);
            _submesh = new PhosTriangleSubmesh(mesh);
            mesh.Submeshes.Add(_submesh);
            int v = _firstVertex;
            _submesh.AddQuadAsTriangles(v, v + 1, v + 2, v + 3);
            _submesh.AddQuadAsTriangles(v + 4, v + 5, v + 6, v + 7);
            _submesh.AddQuadAsTriangles(v + 8, v + 9, v + 10, v + 11);
            _submesh.AddTriangle(v + 12, v + 14, v + 13);
            _submesh.AddTriangle(v + 15, v + 17, v + 16);
        }

        float x = _width * 0.5f;
        float z = _length * 0.5f;
        float h = _height;
        float slope = System.MathF.Sqrt(_length * _length + _height * _height);

        // floor
        Put(mesh, 0, -x, 0f, -z, 0f, 0f);
        Put(mesh, 1, x, 0f, -z, _width, 0f);
        Put(mesh, 2, x, 0f, z, _width, _length);
        Put(mesh, 3, -x, 0f, z, 0f, _length);
        // wall at the high end
        Put(mesh, 4, x, 0f, z, _width, 0f);
        Put(mesh, 5, x, h, z, _width, _height);
        Put(mesh, 6, -x, h, z, 0f, _height);
        Put(mesh, 7, -x, 0f, z, 0f, 0f);
        // slope
        Put(mesh, 8, -x, 0f, -z, 0f, 0f);
        Put(mesh, 9, -x, h, z, 0f, slope);
        Put(mesh, 10, x, h, z, _width, slope);
        Put(mesh, 11, x, 0f, -z, _width, 0f);
        // sides
        Put(mesh, 12, -x, 0f, -z, 0f, 0f);
        Put(mesh, 13, -x, 0f, z, _length, 0f);
        Put(mesh, 14, -x, h, z, _length, _height);
        Put(mesh, 15, x, h, z, _length, _height);
        Put(mesh, 16, x, 0f, z, _length, 0f);
        Put(mesh, 17, x, 0f, -z, 0f, 0f);

        PhosNormals.Recalculate(mesh, _submesh!, 0, TriangleCount);
        PhosNormals.Tangents(mesh, _submesh!, 0, TriangleCount, _firstVertex, VertexCount);
        uploadHint[MeshUploadHint.Flag.Geometry] = setup;
    }

    // UVs are given counting up from the floor and the picture's top row is V = 0 here, hence the flip
    private void Put(PhosMesh mesh, int index, float px, float py, float pz, float u, float v)
    {
        int i = _firstVertex + index;
        mesh.RawPositions[i] = new float3(px, py, pz);
        mesh.RawUV0s[i] = new float2(u * _uvScale.x, 1f - v * _uvScale.y);
    }

    protected override void ClearMeshData()
    {
        _submesh = null;
    }

    // a wedge is convex so its hull is exact
    public void CreateCollider()
    {
        var collider = Slot.AttachComponent<ConvexHullCollider>();
        collider.Mesh.Target = this;
    }
}
