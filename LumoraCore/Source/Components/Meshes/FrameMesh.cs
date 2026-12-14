// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Core.Phos;
using Lumora.Script;

namespace Lumora.Core.Components.Meshes;

// faces local -Z, the centre stays open
[ComponentCategory("Assets/Meshes")]
public class FrameMesh : ProceduralMesh
{
    private const int VertexCount = 8;
    private const int TriangleCount = 8;

    [Quantity(typeof(DistanceKind))]
    [OldName("ContentSize")]
    public readonly Sync<float2> OpeningSize;

    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Thickness;

    public readonly Sync<float2> UVScale;

    private PhosTriangleSubmesh? _submesh;
    private int _firstVertex;
    private float2 _size;
    private float _thickness;
    private float2 _uvScale;

    public FrameMesh()
    {
        OpeningSize = new Sync<float2>(this, float2.One);
        Thickness = new Sync<float>(this, 0.1f);
        UVScale = new Sync<float2>(this, float2.One);
    }

    public override void OnAwake()
    {
        base.OnAwake();
        SubscribeToChanges(OpeningSize);
        SubscribeToChanges(Thickness);
        SubscribeToChanges(UVScale);
    }

    protected override bool BuildsOffThread => true;

    protected override void PrepareAssetUpdateData()
    {
        var size = OpeningSize.Value;
        _size = new float2(Finite(size.x), Finite(size.y));
        _thickness = Finite(Thickness.Value);
        _uvScale = UVScale.Value;
    }

    private static float Finite(float value) => float.IsFinite(value) ? value : 0f;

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
            // corner i holds its outer vertex at 2i and its inner one at 2i + 1, clockwise from the top left
            for (int i = 0; i < 4; i++)
            {
                int a = i * 2;
                _submesh.AddQuadAsTriangles(_firstVertex + a % 8, _firstVertex + (a + 2) % 8,
                    _firstVertex + (a + 3) % 8, _firstVertex + (a + 1) % 8);
            }
        }

        float2 half = _size * 0.5f;
        // inner UVs scale by content / (content + one border), not two borders, saved frames are textured that way
        float2 inner = new float2(Ratio(_size.x), Ratio(_size.y));
        for (int i = 0; i < 4; i++)
        {
            float sx = i is 0 or 3 ? -1f : 1f;
            float sy = i is 2 or 3 ? -1f : 1f;
            int outer = _firstVertex + i * 2;
            int innerVertex = outer + 1;
            mesh.RawPositions[outer] = new float3((half.x + _thickness) * sx, (half.y + _thickness) * sy, 0f);
            mesh.RawPositions[innerVertex] = new float3(half.x * sx, half.y * sy, 0f);
            mesh.RawUV0s[outer] = new float2(sx * 0.5f + 0.5f, 0.5f - sy * 0.5f) * _uvScale;
            mesh.RawUV0s[innerVertex] = new float2(sx * inner.x * 0.5f + 0.5f, 0.5f - sy * inner.y * 0.5f) * _uvScale;
        }
        // V flipped from the bottom-up layout above so the pictures bottom row runs along the top edge, thats how
        // saved frames are textured
        for (int i = 0; i < VertexCount; i++)
        {
            int v = _firstVertex + i;
            var uv = mesh.RawUV0s[v];
            mesh.RawUV0s[v] = new float2(uv.x, 1f - uv.y);
            mesh.RawNormals[v] = float3.Backward;
        }
        PhosNormals.Tangents(mesh, _submesh!, 0, TriangleCount, _firstVertex, VertexCount);
        meshChanges[MeshChanges.Part.Geometry] = setup;
    }

    private float Ratio(float content)
    {
        float total = content + _thickness;
        return System.MathF.Abs(total) > 1e-9f ? content / total : 0f;
    }

    protected override void ClearMeshData()
    {
        _submesh = null;
    }

    public void CreateBoxCollider()
    {
        var collider = Slot.AttachComponent<BoxCollider>();
        collider.Size.CreateDrive(() =>
        {
            var size = OpeningSize.Value;
            float border = Thickness.Value * 2f;
            return new float3(size.x + border, size.y + border, 0.01f);
        });
    }
}
