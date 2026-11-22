// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Lumora.Core.Components.Meshes;

// V is measured in tube circumferences to preserve texture aspect as radius changes - xlinka
[ComponentCategory("Assets/Procedural Meshes")]
public class MultiSegmentMesh : ProceduralMesh
{
    // three or more
    public readonly Sync<int> Sides;

    public readonly Sync<bool> FlipNormalDirection;

    public readonly SyncList<MultiSegmentPart> Segments;

    private float3[] _pointA = Array.Empty<float3>();
    private float3[] _pointB = Array.Empty<float3>();
    private float[] _radius = Array.Empty<float>();
    private int _count;
    private int _sides;
    private bool _flip;

    private float[] _cos = Array.Empty<float>();
    private float[] _sin = Array.Empty<float>();
    private PhosTriangleSubmesh? _submesh;
    private int _builtCount = -1;
    private int _builtSides = -1;

    public MultiSegmentMesh()
    {
        Sides = new Sync<int>(this, 3);
        FlipNormalDirection = new Sync<bool>(this, false);
        Segments = new SyncList<MultiSegmentPart>();
    }

    public override void OnAwake()
    {
        base.OnAwake();
        SubscribeToChanges(Sides);
        SubscribeToChanges(FlipNormalDirection);
        Segments.ElementsAdded += (list, index, count) =>
        {
            for (int i = index; i < index + count && i < list.Count; i++)
                list.GetElement(i).Listen(MeshChanged);
            MeshChanged();
        };
        Segments.ElementsRemoved += (_, _, _) => MeshChanged();
        foreach (var segment in Segments)
            segment.Listen(MeshChanged);
    }

    protected override bool BuildsOffThread => true;

    protected override void PrepareAssetUpdateData()
    {
        int count = Segments.Count;
        if (_pointA.Length < count)
        {
            int size = System.Math.Max(count, _pointA.Length * 2);
            Array.Resize(ref _pointA, size);
            Array.Resize(ref _pointB, size);
            Array.Resize(ref _radius, size);
        }
        for (int i = 0; i < count; i++)
        {
            var segment = Segments[i];
            _pointA[i] = Finite(segment.PointA.Value);
            _pointB[i] = Finite(segment.PointB.Value);
            float radius = segment.Radius.Value;
            _radius[i] = float.IsFinite(radius) ? radius : 0f;
        }
        _count = count;
        _sides = System.Math.Max(Sides.Value, 3);
        _flip = FlipNormalDirection.Value;
    }

    protected override void UpdateMeshData(PhosMesh mesh)
    {
        int n = _sides, count = _count;
        int perVertices = 4 * n + 2, perTriangles = 4 * n - 4;
        if (_submesh == null || count != _builtCount || n != _builtSides)
        {
            mesh.Clear();
            mesh.HasNormals = true;
            mesh.HasTangents = true;
            mesh.SetHasUV(0, true);
            mesh.IncreaseVertexCount(count * perVertices);
            _submesh = new PhosTriangleSubmesh(mesh);
            mesh.Submeshes.Add(_submesh);
            _submesh.SetCount(count * perTriangles);
            for (int s = 0; s < count; s++)
                Connect(_submesh, s * perVertices, s * perTriangles, n);
            if (_cos.Length != n)
            {
                _cos = new float[n];
                _sin = new float[n];
            }
            for (int i = 0; i < n; i++)
            {
                float angle = MathF.PI * 2f * i / n;
                _cos[i] = MathF.Cos(angle);
                _sin[i] = MathF.Sin(angle);
            }
            _builtCount = count;
            _builtSides = n;
        }

        for (int s = 0; s < count; s++)
            Place(mesh, s * perVertices, n, _pointA[s], _pointB[s], _radius[s]);
    }

    // rings at A and B with a seam copy each, then the cap at A and the cap at B
    private static void Connect(PhosTriangleSubmesh submesh, int first, int triangle, int n)
    {
        int ringA = first, ringB = first + n + 1, capA = first + 2 * n + 2, capB = first + 3 * n + 2;
        for (int j = 0; j < n; j++)
        {
            submesh.SetQuadAsTriangles(ringA + j, ringB + j, ringB + j + 1, ringA + j + 1, triangle, triangle + 1);
            triangle += 2;
        }
        for (int i = 1; i < n - 1; i++)
            submesh.SetTriangle(triangle++, capA, capA + i + 1, capA + i);
        for (int i = 1; i < n - 1; i++)
            submesh.SetTriangle(triangle++, capB, capB + i, capB + i + 1);
    }

    private void Place(PhosMesh mesh, int first, int n, float3 a, float3 b, float radius)
    {
        // the ring turns about the direction the tube is built along, flipping that turns it the other way round so
        // every face ends up looking in
        float3 along = _flip ? a - b : b - a;
        float3 z = along.LengthSquared > 1e-20f ? along.Normalized : float3.Forward;
        float3 hint = MathF.Abs(z.y) > 0.999f ? float3.Right : float3.Up;
        float3 x = float3.Cross(hint, z).Normalized;
        float3 y = float3.Cross(z, x);
        float sign = _flip ? -1f : 1f;
        float far = (b - a).Length / MathF.Max(0.001f, radius * MathF.PI * 2f);

        var positions = mesh.RawPositions;
        var normals = mesh.RawNormals;
        var tangents = mesh.RawTangents;
        var uvs = mesh.RawUV0s;
        int ringA = first, ringB = first + n + 1, capA = first + 2 * n + 2, capB = first + 3 * n + 2;
        for (int k = 0; k <= n; k++)
        {
            int i = k == n ? 0 : k;
            float3 radial = x * -_cos[i] + y * _sin[i];
            var tangent = new float4(x * _sin[i] + y * _cos[i], 1f);
            float u = (float)k / n;
            positions[ringA + k] = a + radial * radius;
            positions[ringB + k] = b + radial * radius;
            normals[ringA + k] = radial * sign;
            normals[ringB + k] = radial * sign;
            tangents[ringA + k] = tangent;
            tangents[ringB + k] = tangent;
            uvs[ringA + k] = new float2(u, 0f);
            uvs[ringB + k] = new float2(u, far);
            if (k == n)
                continue;
            positions[capA + k] = a + radial * radius;
            positions[capB + k] = b + radial * radius;
            normals[capA + k] = -z;
            normals[capB + k] = z;
            tangents[capA + k] = new float4(-x, 1f);
            tangents[capB + k] = new float4(x, 1f);
            uvs[capA + k] = float2.Zero;
            uvs[capB + k] = float2.Zero;
        }
    }

    private static float3 Finite(float3 v)
        => new(float.IsFinite(v.x) ? v.x : 0f, float.IsFinite(v.y) ? v.y : 0f, float.IsFinite(v.z) ? v.z : 0f);

    protected override void ClearMeshData()
    {
        _submesh = null;
        _builtCount = -1;
        _builtSides = -1;
    }
}
