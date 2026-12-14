// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Core.Phos;
using Lumora.Script;

namespace Lumora.Core.Components.Meshes;

[ComponentCategory("Assets/Meshes")]
public class BoxEdgesMesh : ProceduralMesh
{
    private const int Edges = 12;

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> Size;

    [Quantity(typeof(DistanceKind))]
    [OldName("TubeRadius")]
    public readonly Sync<float> EdgeRadius;

    [OldName("SegmentPoints")]
    public readonly Sync<int> EdgeSides;

    public readonly Sync<float2> UVScale;

    public readonly Sync<float2> UVOffset;

    private PhosTriangleSubmesh? _submesh;
    private int _firstVertex;
    private int _builtSides;
    private int _sides;
    private float3 _size;
    private float _radius;
    private float2 _uvScale;
    private float2 _uvOffset;

    public BoxEdgesMesh()
    {
        Size = new Sync<float3>(this, float3.One);
        EdgeRadius = new Sync<float>(this, 0.005f);
        EdgeSides = new Sync<int>(this, 6);
        UVScale = new Sync<float2>(this, float2.One);
        UVOffset = new Sync<float2>(this, float2.Zero);
    }

    public override void OnAwake()
    {
        base.OnAwake();
        SubscribeToChanges(Size);
        SubscribeToChanges(EdgeRadius);
        SubscribeToChanges(EdgeSides);
        SubscribeToChanges(UVScale);
        SubscribeToChanges(UVOffset);
    }

    protected override bool BuildsOffThread => true;

    protected override void PrepareAssetUpdateData()
    {
        _sides = System.Math.Clamp(EdgeSides.Value, 3, 64);
        _size = Size.Value;
        float radius = EdgeRadius.Value;
        _radius = float.IsFinite(radius) ? System.MathF.Max(0f, radius) : 0f;
        _uvScale = UVScale.Value;
        _uvOffset = UVOffset.Value;
    }

    protected override void UpdateMeshData(PhosMesh mesh)
    {
        int perEdge = CappedTube.VertexCount(_sides);
        bool setup = _submesh == null || _builtSides != _sides;
        if (setup)
        {
            mesh.Clear();
            mesh.HasNormals = true;
            mesh.HasTangents = true;
            mesh.HasUV0s = true;
            _firstVertex = mesh.VertexCount;
            mesh.IncreaseVertexCount(perEdge * Edges);
            _submesh = new PhosTriangleSubmesh(mesh);
            mesh.Submeshes.Add(_submesh);
            for (int edge = 0; edge < Edges; edge++)
                CappedTube.Connect(_submesh, _firstVertex + edge * perEdge, _sides);
            _builtSides = _sides;
        }

        float3 h = _size * 0.5f;
        int e = 0;
        Edge(mesh, e++, perEdge, new float3(-h.x, -h.y, -h.z), new float3(-h.x, h.y, -h.z));
        Edge(mesh, e++, perEdge, new float3(-h.x, h.y, -h.z), new float3(-h.x, h.y, h.z));
        Edge(mesh, e++, perEdge, new float3(-h.x, h.y, h.z), new float3(-h.x, -h.y, h.z));
        Edge(mesh, e++, perEdge, new float3(-h.x, -h.y, h.z), new float3(-h.x, -h.y, -h.z));
        Edge(mesh, e++, perEdge, new float3(-h.x, -h.y, -h.z), new float3(h.x, -h.y, -h.z));
        Edge(mesh, e++, perEdge, new float3(-h.x, h.y, -h.z), new float3(h.x, h.y, -h.z));
        Edge(mesh, e++, perEdge, new float3(-h.x, -h.y, h.z), new float3(h.x, -h.y, h.z));
        Edge(mesh, e++, perEdge, new float3(-h.x, h.y, h.z), new float3(h.x, h.y, h.z));
        Edge(mesh, e++, perEdge, new float3(h.x, -h.y, -h.z), new float3(h.x, h.y, -h.z));
        Edge(mesh, e++, perEdge, new float3(h.x, h.y, -h.z), new float3(h.x, h.y, h.z));
        Edge(mesh, e++, perEdge, new float3(h.x, h.y, h.z), new float3(h.x, -h.y, h.z));
        Edge(mesh, e++, perEdge, new float3(h.x, -h.y, h.z), new float3(h.x, -h.y, -h.z));
        PhosNormals.Tangents(mesh, _submesh!, 0, CappedTube.TriangleCount(_sides) * Edges, _firstVertex, perEdge * Edges);
        meshChanges[MeshChanges.Part.Geometry] = setup;
    }

    private void Edge(PhosMesh mesh, int edge, int perEdge, float3 a, float3 b)
        => CappedTube.Write(mesh, _firstVertex + edge * perEdge, _sides, a, b, _radius, _uvScale, _uvOffset);

    protected override void ClearMeshData()
    {
        _submesh = null;
    }

    public void CreateBoxCollider()
    {
        var collider = Slot.AttachComponent<BoxCollider>();
        collider.Size.CreateDrive(() => Size.Value + float3.One * (EdgeRadius.Value * 2f));
    }
}
