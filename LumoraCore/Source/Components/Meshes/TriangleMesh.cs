// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Lumora.Core.Components.Meshes;

// front faces along cross(Vertex1 - Vertex0, Vertex2 - Vertex0), the default one faces -Z like a quad
[ComponentCategory("Assets/Meshes")]
public class TriangleMesh : ProceduralMesh
{
    public readonly MeshCorner Vertex0;
    public readonly MeshCorner Vertex1;
    public readonly MeshCorner Vertex2;

    // off = each vertexs own Normal, turned round on the back face
    [OldName("AutoNormals")]
    public readonly Sync<bool> ComputeNormals;

    // off = each vertexs own Tangent
    [OldName("AutoTangents")]
    public readonly Sync<bool> ComputeTangents;

    [OldName("DualSided")]
    public readonly Sync<bool> DoubleSided;

    private PhosTriangleSubmesh? _submesh;
    private int _firstVertex;
    private bool _builtDualSided;
    private bool _dualSided;
    private bool _autoNormals;
    private bool _autoTangents;
    private readonly float3[] _positions = new float3[3];
    private readonly float3[] _normals = new float3[3];
    private readonly float4[] _tangents = new float4[3];
    private readonly color[] _colors = new color[3];
    private readonly float2[] _uvs = new float2[12];

    public TriangleMesh()
    {
        // V counts down from the top so the picture stands upright on the default triangle
        Vertex0 = new MeshCorner(new float3(-1f, -1f, 0f), new float2(0f, 1f));
        Vertex1 = new MeshCorner(new float3(0f, 1f, 0f), new float2(0.5f, 0f));
        Vertex2 = new MeshCorner(new float3(1f, -1f, 0f), new float2(1f, 1f));
        ComputeNormals = new Sync<bool>(this, true);
        ComputeTangents = new Sync<bool>(this, true);
        DoubleSided = new Sync<bool>(this, false);
    }

    public MeshCorner this[int index] => index switch
    {
        0 => Vertex0,
        1 => Vertex1,
        _ => Vertex2,
    };

    public override void OnAwake()
    {
        base.OnAwake();
        SubscribeToChanges(ComputeNormals);
        SubscribeToChanges(ComputeTangents);
        SubscribeToChanges(DoubleSided);
        Vertex0.Listen(MeshChanged);
        Vertex1.Listen(MeshChanged);
        Vertex2.Listen(MeshChanged);
    }

    protected override void PrepareAssetUpdateData()
    {
        _dualSided = DoubleSided.Value;
        _autoNormals = ComputeNormals.Value;
        _autoTangents = ComputeTangents.Value;
        for (int i = 0; i < 3; i++)
        {
            var vertex = this[i];
            _positions[i] = Finite(vertex.Position.Value);
            _normals[i] = vertex.Normal.Value;
            _tangents[i] = vertex.Tangent.Value;
            _colors[i] = vertex.Color.Value;
            for (int channel = 0; channel < 4; channel++)
                _uvs[i * 4 + channel] = vertex.GetUV(channel);
        }
    }

    private static float3 Finite(float3 v)
        => new(float.IsFinite(v.x) ? v.x : 0f, float.IsFinite(v.y) ? v.y : 0f, float.IsFinite(v.z) ? v.z : 0f);

    protected override void UpdateMeshData(PhosMesh mesh)
    {
        bool setup = _submesh == null || _builtDualSided != _dualSided;
        if (setup)
        {
            mesh.Clear();
            mesh.HasNormals = true;
            mesh.HasTangents = true;
            mesh.HasColors = true;
            for (int channel = 0; channel < 4; channel++)
                mesh.SetHasUV(channel, true);
            _firstVertex = mesh.VertexCount;
            mesh.IncreaseVertexCount(_dualSided ? 6 : 3);
            _submesh = new PhosTriangleSubmesh(mesh);
            mesh.Submeshes.Add(_submesh);
            _submesh.AddTriangle(_firstVertex, _firstVertex + 2, _firstVertex + 1);
            if (_dualSided)
                _submesh.AddTriangle(_firstVertex + 3, _firstVertex + 4, _firstVertex + 5);
            _builtDualSided = _dualSided;
        }

        float3 face = -float3.Cross(_positions[2] - _positions[0], _positions[1] - _positions[0]);
        face = face.LengthSquared > 1e-24f ? face.Normalized : float3.Backward;
        int sides = _dualSided ? 2 : 1;
        for (int side = 0; side < sides; side++)
        {
            float flip = side == 0 ? 1f : -1f;
            for (int i = 0; i < 3; i++)
            {
                int v = _firstVertex + side * 3 + i;
                mesh.RawPositions[v] = _positions[i];
                mesh.RawNormals[v] = (_autoNormals ? face : _normals[i]) * flip;
                mesh.RawTangents[v] = _tangents[i];
                mesh.RawColors[v] = _colors[i];
                for (int channel = 0; channel < 4; channel++)
                    mesh.SetUV(channel, v, _uvs[i * 4 + channel]);
            }
        }
        if (_autoTangents)
            PhosNormals.Tangents(mesh, _submesh!, 0, sides, _firstVertex, sides * 3);
        meshChanges[MeshChanges.Part.Geometry] = setup;
    }

    protected override void ClearMeshData()
    {
        _submesh = null;
    }

    public void CreateCollider()
    {
        var collider = Slot.AttachComponent<ConvexHullCollider>();
        collider.Mesh.Target = this;
    }
}
