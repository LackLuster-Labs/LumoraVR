// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Core.Phos;

// Shared grid vertices connect soft-body constraints; flat shading uses six vertices per cell. LegacyLayout preserves +Z winding against -Z normals and bottom-up V. - xlinka
public class PhosGrid : PhosShape
{
    public float2 Size = float2.One;
    public float2 UVScale = float2.One;
    public float2 UVOffset = float2.Zero;

    // a node's offset before Rotation, nodes counted from the bottom left. null leaves the grid flat
    public Func<int, int, float3>? PointDisplacement;

    public readonly int SegmentsX;
    public readonly int SegmentsY;
    public readonly bool FlatShading;
    public readonly bool LegacyLayout;

    public PhosVertex FirstVertex;

    private readonly PhosTriangleSubmesh _submesh;
    private readonly int _firstTriangle;
    private readonly int _cols;
    private readonly int _rows;
    private readonly int _totalVertices;
    private float3[]? _nodes;
    private float2[]? _nodeUVs;

    public PhosGrid(PhosTriangleSubmesh submesh, int segmentsX, int segmentsY, bool flatShading = false, bool legacyLayout = false)
        : base(submesh.Mesh)
    {
        LegacyLayout = legacyLayout;
        _submesh = submesh;
        SegmentsX = System.Math.Max(1, segmentsX);
        SegmentsY = System.Math.Max(1, segmentsY);
        FlatShading = flatShading;
        _cols = SegmentsX + 1;
        _rows = SegmentsY + 1;
        _totalVertices = flatShading ? SegmentsX * SegmentsY * 6 : _cols * _rows;

        Mesh.HasNormals = true;
        Mesh.HasTangents = true;
        Mesh.HasUV0s = true;

        Mesh.IncreaseVertexCount(_totalVertices);
        FirstVertex = Mesh.GetVertex(Mesh.VertexCount - _totalVertices);
        int first = FirstVertex.IndexUnsafe;
        _firstTriangle = submesh.IndexCount / 3;

        // wound to face -Z, same way the normals point
        for (int y = 0; y < SegmentsY; y++)
        {
            for (int x = 0; x < SegmentsX; x++)
            {
                if (flatShading)
                {
                    int cell = first + (y * SegmentsX + x) * 6;
                    submesh.AddTriangle(cell, cell + 1, cell + 2);
                    submesh.AddTriangle(cell + 3, cell + 4, cell + 5);
                    continue;
                }
                int v00 = first + y * _cols + x;
                int v10 = v00 + 1;
                int v01 = v00 + _cols;
                int v11 = v01 + 1;
                if (legacyLayout)
                {
                    submesh.AddTriangle(v00, v01, v11);
                    submesh.AddTriangle(v00, v11, v10);
                    continue;
                }
                submesh.AddTriangle(v00, v11, v01);
                submesh.AddTriangle(v00, v10, v11);
            }
        }
    }

    public override void Remove()
    {
        Mesh.RemoveVertices(FirstVertex.Index, _totalVertices, updateSubmeshes: false);
        base.Remove();
    }

    public override void Update()
    {
        int first = FirstVertex.Index;
        var displace = PointDisplacement;
        int nodes = _cols * _rows;
        if (_nodes == null || _nodes.Length != nodes)
        {
            _nodes = new float3[nodes];
            _nodeUVs = new float2[nodes];
        }

        for (int y = 0; y < _rows; y++)
        {
            float fy = (float)y / SegmentsY;
            for (int x = 0; x < _cols; x++)
            {
                float fx = (float)x / SegmentsX;
                var local = new float3((fx - 0.5f) * Size.x, (fy - 0.5f) * Size.y, 0f);
                if (displace != null)
                    local += displace(x, y);
                int node = y * _cols + x;
                _nodes[node] = Rotation * local + Position;
                // V counts down from the top edge, the pictures top row is V = 0
                float v = fy * UVScale.y + UVOffset.y;
                _nodeUVs![node] = new float2(fx * UVScale.x + UVOffset.x, LegacyLayout ? v : 1f - v);
            }
        }

        if (FlatShading)
        {
            for (int y = 0; y < SegmentsY; y++)
            {
                for (int x = 0; x < SegmentsX; x++)
                {
                    int n00 = y * _cols + x;
                    int n10 = n00 + 1;
                    int n01 = n00 + _cols;
                    int n11 = n01 + 1;
                    int cell = first + (y * SegmentsX + x) * 6;
                    bool legacy = LegacyLayout;
                    PutNode(cell, n00);
                    PutNode(cell + 1, legacy ? n01 : n11);
                    PutNode(cell + 2, legacy ? n11 : n01);
                    PutNode(cell + 3, n00);
                    PutNode(cell + 4, legacy ? n11 : n10);
                    PutNode(cell + 5, legacy ? n10 : n11);
                }
            }
        }
        else
        {
            for (int node = 0; node < nodes; node++)
                PutNode(first + node, node);
        }

        if (displace == null)
        {
            var normal = Rotation * float3.Backward;
            var tangent = new float4(Rotation * float3.Right, -1f);
            for (int i = 0; i < _totalVertices; i++)
            {
                Mesh.RawNormals[first + i] = normal;
                Mesh.RawTangents[first + i] = tangent;
            }
            return;
        }
        int triangles = SegmentsX * SegmentsY * 2;
        PhosNormals.Recalculate(Mesh, _submesh, _firstTriangle, triangles);
        PhosNormals.Tangents(Mesh, _submesh, _firstTriangle, triangles, first, _totalVertices);
    }

    private void PutNode(int vertex, int node)
    {
        Mesh.RawPositions[vertex] = _nodes![node];
        Mesh.RawUV0s[vertex] = _nodeUVs![node];
    }
}
