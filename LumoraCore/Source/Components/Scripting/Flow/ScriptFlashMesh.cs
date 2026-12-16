// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Lumora.Core.Components.Scripting;

// every lit card and port of one graph in one mesh, so a whole graph lighting up is still one draw
[ComponentCategory("Hidden")]
public sealed class ScriptFlashMesh : ProceduralMesh
{
    private const int CornerSteps = 3;
    private const int Edge = (CornerSteps + 1) * 4;
    private const int PortEdge = 10;

    // 1 centre vertex for the fill plus 4 rings, the fill edge, two for the band and the glows outer one
    private const int CardVertices = 1 + Edge * 4;
    private const int CardTriangles = Edge * 5;
    private const int PortVertices = 1 + PortEdge * 2;
    private const int PortTriangles = PortEdge * 3;

    private readonly List<ScriptFlashShape> _shapes = new();
    private ScriptFlashShape[] _building = Array.Empty<ScriptFlashShape>();
    private PhosTriangleSubmesh? _submesh;
    private int _lastVertices = -1;
    private int _lastTriangles = -1;

    public int ShapeCount => _shapes.Count;

    public IReadOnlyList<ScriptFlashShape> Shapes => _shapes;

    public void SetShapes(List<ScriptFlashShape> shapes)
    {
        _shapes.Clear();
        _shapes.AddRange(shapes);
        RegenerateMesh();
    }

    protected override void PrepareAssetUpdateData()
    {
        if (_building.Length != _shapes.Count)
            _building = new ScriptFlashShape[_shapes.Count];
        _shapes.CopyTo(_building);
    }

    protected override void UpdateMeshData(PhosMesh mesh)
    {
        int vertices = 0, triangles = 0;
        foreach (var shape in _building)
        {
            vertices += shape.Port ? PortVertices : CardVertices;
            triangles += shape.Port ? PortTriangles : CardTriangles;
        }
        if (_submesh == null || vertices != _lastVertices || triangles != _lastTriangles)
        {
            mesh.Clear();
            mesh.HasNormals = true;
            mesh.HasColors = true;
            mesh.IncreaseVertexCount(vertices);
            _submesh = new PhosTriangleSubmesh(mesh);
            mesh.Submeshes.Add(_submesh);
            _submesh.SetCount(triangles);
            _lastVertices = vertices;
            _lastTriangles = triangles;
        }
        mesh.HasNormals = true;
        mesh.HasColors = true;

        int vertex = 0, triangle = 0;
        foreach (var shape in _building)
        {
            if (shape.Port)
                BuildPort(mesh, _submesh, shape, ref vertex, ref triangle);
            else
                BuildCard(mesh, _submesh, shape, ref vertex, ref triangle);
        }

        meshChanges[MeshChanges.Part.Geometry] = true;
        meshChanges[MeshChanges.Part.Dynamic] = true;
        meshChanges[MeshChanges.Part.Normals] = true;
        meshChanges[MeshChanges.Part.Colors] = true;
    }

    protected override void ClearMeshData()
    {
        _submesh = null;
        _lastVertices = -1;
        _lastTriangles = -1;
    }

    private static void BuildCard(PhosMesh mesh, PhosTriangleSubmesh submesh, in ScriptFlashShape shape, ref int vertex, ref int triangle)
    {
        var normal = shape.Rotation * float3.Forward;
        int middle = vertex;
        Put(mesh, ref vertex, shape.Center, normal, Faded(shape.Tint, shape.Level * shape.Fill));
        int fill = Ring(mesh, shape, 0f, normal, shape.Level * shape.Fill, ref vertex);
        int inner = Ring(mesh, shape, 0f, normal, shape.Level, ref vertex);
        int outer = Ring(mesh, shape, shape.Band, normal, shape.Level, ref vertex);
        int glow = Ring(mesh, shape, shape.Band + shape.Glow, normal, 0f, ref vertex);
        for (int i = 0; i < Edge; i++)
        {
            int next = (i + 1) % Edge;
            submesh.SetTriangle(triangle++, middle, fill + i, fill + next);
            Strip(submesh, inner, outer, i, next, ref triangle);
            Strip(submesh, outer, glow, i, next, ref triangle);
        }
    }

    // rounded outline grown outwards, counter-clockwise from the top right. returns its first vertex
    private static int Ring(PhosMesh mesh, in ScriptFlashShape shape, float grow, in float3 normal, float alpha, ref int vertex)
    {
        int first = vertex;
        float halfWidth = MathF.Max(0f, shape.Size.x * 0.5f);
        float halfHeight = MathF.Max(0f, shape.Size.y * 0.5f);
        float corner = MathF.Min(shape.CornerRadius, MathF.Min(halfWidth, halfHeight));
        var tint = Faded(shape.Tint, alpha);
        for (int quarter = 0; quarter < 4; quarter++)
        {
            float x = quarter is 0 or 3 ? halfWidth - corner : corner - halfWidth;
            float y = quarter is 0 or 1 ? halfHeight - corner : corner - halfHeight;
            for (int step = 0; step <= CornerSteps; step++)
            {
                float angle = (quarter + step / (float)CornerSteps) * MathF.PI * 0.5f;
                var local = new float3(x + MathF.Cos(angle) * (corner + grow), y + MathF.Sin(angle) * (corner + grow), 0f);
                Put(mesh, ref vertex, shape.Center + shape.Rotation * local, normal, tint);
            }
        }
        return first;
    }

    private static void BuildPort(PhosMesh mesh, PhosTriangleSubmesh submesh, in ScriptFlashShape shape, ref int vertex, ref int triangle)
    {
        var normal = shape.Rotation * float3.Forward;
        int middle = vertex;
        var lit = Faded(shape.Tint, shape.Level);
        Put(mesh, ref vertex, shape.Center, normal, lit);
        int solid = Round(mesh, shape, shape.Size.x, normal, lit, ref vertex);
        int glow = Round(mesh, shape, shape.Size.x + shape.Glow, normal, Faded(shape.Tint, 0f), ref vertex);
        for (int i = 0; i < PortEdge; i++)
        {
            int next = (i + 1) % PortEdge;
            submesh.SetTriangle(triangle++, middle, solid + i, solid + next);
            Strip(submesh, solid, glow, i, next, ref triangle);
        }
    }

    private static int Round(PhosMesh mesh, in ScriptFlashShape shape, float radius, in float3 normal, in color tint, ref int vertex)
    {
        int first = vertex;
        for (int i = 0; i < PortEdge; i++)
        {
            float angle = i / (float)PortEdge * MathF.PI * 2f;
            Put(mesh, ref vertex, shape.Center + shape.Rotation * new float3(MathF.Cos(angle) * radius, MathF.Sin(angle) * radius, 0f), normal, tint);
        }
        return first;
    }

    private static void Strip(PhosTriangleSubmesh submesh, int inner, int outer, int i, int next, ref int triangle)
    {
        submesh.SetTriangle(triangle++, inner + i, outer + i, outer + next);
        submesh.SetTriangle(triangle++, inner + i, outer + next, inner + next);
    }

    private static color Faded(in color tint, float alpha) => new(tint.r, tint.g, tint.b, alpha);

    private static void Put(PhosMesh mesh, ref int vertex, in float3 position, in float3 normal, in color tint)
    {
        mesh.RawPositions[vertex] = position;
        mesh.RawNormals[vertex] = normal;
        mesh.RawColors[vertex] = tint;
        vertex++;
    }
}
