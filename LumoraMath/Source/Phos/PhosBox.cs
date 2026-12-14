// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Core.Phos.Collections;

namespace Lumora.Core.Phos;

public class PhosBox : PhosShape
{
    public const int TOTAL_VERTICES = 24;
    public const int TOTAL_TRIANGLES = 12;

    public PhosVertex FirstVertex;

    public float3 Size = float3.One;

    public float3 UVScale = float3.One;

    // null = no vertex colors
    public color? Color;

    public PhosBox(PhosVertex firstVertex) : base(firstVertex.Mesh)
    {
        FirstVertex = firstVertex;
    }

    public PhosBox(PhosTriangleSubmesh submesh) : base(submesh.Mesh)
    {
        // Set channel flags before adding vertices so their arrays are sized. - xlinka
        Mesh.HasNormals = true;
        Mesh.HasTangents = true;
        Mesh.HasUV0s = true;

        FirstVertex = AddCubeGeometry(submesh, AllTriangles);
    }

    public override void Remove()
    {
        Mesh.RemoveVertices(FirstVertex.Index, TOTAL_VERTICES, updateSubmeshes: false);
        base.Remove();
    }

    public override void Update()
    {
        Mesh.HasColors = Color.HasValue;
        UpdateUnsafe(FirstVertex.Index);
    }

    public void UpdateUnsafe(int index)
    {
        UpdateBoxVertices(Mesh, index, Size, UVScale, Position, Rotation, Color);
    }

    public static void ConnectTrianglesUnsafe(int firstVertex, int firstTriangle, PhosTriangleSubmesh submesh)
    {
        for (int face = 0; face < 6; face++)
        {
            int vertexOffset = face * 4;
            submesh.SetQuadAsTriangles(
                firstVertex + vertexOffset,
                firstVertex + vertexOffset + 1,
                firstVertex + vertexOffset + 2,
                firstVertex + vertexOffset + 3,
                firstTriangle,
                firstTriangle + 1
            );
            firstTriangle += 2;
        }
    }

    public static PhosVertex AddCubeGeometry(PhosTriangleSubmesh submesh, PhosTriangleCollection? triangles = null)
    {
        PhosMesh mesh = submesh.Mesh;

        mesh.IncreaseVertexCount(TOTAL_VERTICES);
        PhosVertex firstVertex = mesh.GetVertex(mesh.VertexCount - TOTAL_VERTICES);
        int firstVertexIndex = firstVertex.IndexUnsafe;

        int firstTriangle = 0;
        for (int i = 0; i < TOTAL_TRIANGLES; i++)
        {
            PhosTriangle triangle = submesh.AddTriangle();
            if (i == 0)
                firstTriangle = triangle.IndexUnsafe;

            triangles?.Add(triangle);
        }

        ConnectTrianglesUnsafe(firstVertexIndex, firstTriangle, submesh);

        return firstVertex;
    }

    private static float3 GetVertexOffset(float2 corner, float3 halfSize, int face)
    {
        return face switch
        {
            0 => new float3(corner.y * halfSize.x, corner.x * halfSize.y, 0f),    // Forward (+Z)
            1 => new float3(corner.x * halfSize.x, corner.y * halfSize.y, 0f),    // Backward (-Z)
            2 => new float3(corner.x * halfSize.x, 0f, corner.y * halfSize.z),    // Up (+Y)
            3 => new float3(corner.y * halfSize.x, 0f, corner.x * halfSize.z),    // Down (-Y)
            4 => new float3(0f, corner.y * halfSize.y, corner.x * halfSize.z),    // Right (+X)
            5 => new float3(0f, corner.x * halfSize.y, corner.y * halfSize.z),    // Left (-X)
            _ => float3.Zero,
        };
    }

    public static void UpdateAxisAlignedBoxVertices(PhosMesh mesh, int index, float3 from, float3 to, float3 uvScale, color? color)
    {
        float3 center = (from + to) * 0.5f;
        float3 size = LuminaMath.Abs(to - from);
        UpdateBoxVertices(mesh, index, size, uvScale, center, null, color);
    }

    public static void UpdateBoxVertices(PhosMesh mesh, int index, float3 size, float3 uvScale,
        float3? position, floatQ? rotation, color? color)
    {
        float3 halfSize = size / 2f;

        PositionQuad(index, float3.Forward, halfSize.z, halfSize, new float2(uvScale.y, uvScale.x), 0, mesh, position, rotation, color);
        PositionQuad(index, float3.Backward, halfSize.z, halfSize, new float2(uvScale.x, uvScale.y), 1, mesh, position, rotation, color);
        PositionQuad(index, float3.Up, halfSize.y, halfSize, new float2(uvScale.x, uvScale.z), 2, mesh, position, rotation, color);
        PositionQuad(index, float3.Down, halfSize.y, halfSize, new float2(uvScale.z, uvScale.x), 3, mesh, position, rotation, color);
        PositionQuad(index, float3.Right, halfSize.x, halfSize, new float2(uvScale.z, uvScale.y), 4, mesh, position, rotation, color);
        PositionQuad(index, float3.Left, halfSize.x, halfSize, new float2(uvScale.y, uvScale.z), 5, mesh, position, rotation, color);
    }

    private static void PositionQuad(int index, float3 sideDir, float offset, float3 halfSize,
        float2 uvScale, int face, PhosMesh mesh, float3? position, floatQ? rotation, color? color)
    {
        float3 facePos = sideDir * offset;
        float3 normal = sideDir;

        float3 tangentDir = GetVertexOffset(new float2(1f, 0f), float3.One, face) - GetVertexOffset(new float2(-1f, 0f), float3.One, face);
        float3 bitangentDir = GetVertexOffset(new float2(0f, 1f), float3.One, face) - GetVertexOffset(new float2(0f, -1f), float3.One, face);

        int tangentSign = LuminaMath.Dot(LuminaMath.Cross(normal, tangentDir), bitangentDir) < 0f ? -1 : 1;

        if (rotation.HasValue)
        {
            normal = rotation.Value * normal;
            tangentDir = rotation.Value * tangentDir;
        }

        float4 tangent = new float4(tangentDir, tangentSign);

        for (int i = 0; i < 4; i++)
        {
            float2 corner = i switch
            {
                0 => new float2(-1f, 1f),   // Upper left
                1 => new float2(1f, 1f),    // Upper right
                2 => new float2(1f, -1f),   // Lower right
                3 => new float2(-1f, -1f),  // Lower left
                _ => throw new Exception("Box vertex index out of range"),
            };

            int vertexIndex = index + face * 4 + i;

            float3 pos = facePos + GetVertexOffset(corner, halfSize, face);
            if (rotation.HasValue)
                pos = rotation.Value * pos;
            if (position.HasValue)
                pos += position.Value;

            mesh.RawPositions[vertexIndex] = pos;
            mesh.RawNormals[vertexIndex] = normal;
            mesh.RawTangents[vertexIndex] = tangent;
            mesh.RawUV0s[vertexIndex] = corner * 0.5f * uvScale;

            if (color.HasValue)
            {
                mesh.RawColors[vertexIndex] = color.Value;
            }
        }
    }
}
