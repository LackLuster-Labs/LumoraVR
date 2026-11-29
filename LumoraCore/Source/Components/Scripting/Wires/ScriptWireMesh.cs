// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components.Meshes;
using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Lumora.Core.Components.Scripting;

[ComponentCategory("Hidden")]
public sealed class ScriptWireMesh : ProceduralMesh
{
    public const float Radius = 0.004f;
    private const int Sides = 10;
    public const int Rings = 32;

    // pulses get rebuilt every frame they move so a lighter tube, a fifth of a wires length doesnt need a wires rings -xlinka
    private const int PulseSides = 6;
    private const int PulseRings = 12;

    // metres of wire per repeat of a lengthwise pattern
    public const float StreamSpacing = 0.12f;

    // writes wire length into UV0.u in units of StreamSpacing so a scrolled pattern runs at the same pace on every
    // wire
    // set before the first wires
    public bool Lengthwise { get; set; }

    private readonly List<ScriptWireCurve> _wires = new();
    private ScriptWireCurve[] _building = Array.Empty<ScriptWireCurve>();
    private PhosTriangleSubmesh? _submesh;
    private int _lastVertexCount = -1;
    private int _lastTriangleCount = -1;

    public int WireCount => _wires.Count;

    public void SetWires(IReadOnlyList<ScriptWireCurve> wires)
    {
        _wires.Clear();
        _wires.AddRange(wires);
        RegenerateMesh();
    }

    protected override void PrepareAssetUpdateData()
    {
        if (_building.Length != _wires.Count)
            _building = new ScriptWireCurve[_wires.Count];
        _wires.CopyTo(_building);
    }

    protected override void UpdateMeshData(PhosMesh mesh)
    {
        int vertexCount = 0;
        int triangleCount = 0;
        foreach (var wire in _building)
        {
            Shape(wire, out int rings, out int sides);
            vertexCount += rings * sides;
            triangleCount += (rings - 1) * sides * 2;
        }
        bool topologyChanged = _submesh == null || vertexCount != _lastVertexCount || triangleCount != _lastTriangleCount;
        if (topologyChanged)
        {
            mesh.Clear();
            mesh.HasNormals = true;
            mesh.HasColors = true;
            mesh.HasUV0s = Lengthwise;
            mesh.IncreaseVertexCount(vertexCount);
            _submesh = new PhosTriangleSubmesh(mesh);
            mesh.Submeshes.Add(_submesh);
            _submesh.SetCount(triangleCount);
            _lastVertexCount = vertexCount;
            _lastTriangleCount = triangleCount;
        }
        mesh.HasNormals = true;
        mesh.HasColors = true;

        int vertex = 0;
        int triangle = 0;
        foreach (var wire in _building)
            BuildWire(mesh, _submesh!, wire, Lengthwise, ref vertex, ref triangle);

        // positions change when a card moves or a pulse advances, even with the same topology
        uploadHint[MeshUploadHint.Flag.Geometry] = true;
        uploadHint[MeshUploadHint.Flag.Dynamic] = true;
        uploadHint[MeshUploadHint.Flag.Normals] = true;
        uploadHint[MeshUploadHint.Flag.Colors] = true;
        uploadHint[MeshUploadHint.Flag.UV0] = Lengthwise;
    }

    protected override void ClearMeshData()
    {
        _submesh = null;
        _lastVertexCount = -1;
        _lastTriangleCount = -1;
    }

    private static void Shape(in ScriptWireCurve wire, out int rings, out int sides)
    {
        rings = wire.Pulse ? PulseRings : RingsFor(wire);
        sides = wire.Pulse ? PulseSides : Sides;
    }

    // choose ring count so chord error stays below a tenth of tube radius - xlinka
    public static int RingsFor(in ScriptWireCurve wire)
    {
        ControlPoints(wire, out var p0, out var p1, out var p2, out var p3);
        var first = p0 - p1 * 2f + p2;
        var second = p1 - p2 * 2f + p3;
        var chord = p3 - p0;
        float length = chord.Length;
        if (length > 1e-6f)
        {
            // along a chord the control points never turn back on, so the curve doesnt either and only its bend away
            // from the chord can show
            var along = chord / length;
            if (float3.Dot(p1 - p0, along) >= 0f && float3.Dot(p2 - p1, along) >= 0f && float3.Dot(p3 - p2, along) >= 0f)
            {
                first -= along * float3.Dot(first, along);
                second -= along * float3.Dot(second, along);
            }
        }
        float bend = MathF.Max(first.Length, second.Length);
        float tolerance = Radius * MathF.Max(MathF.Abs(wire.Width), 1e-3f) * 0.1f;
        // a piecewise line through n segments of a cubic is off by at most 3/4 of its biggest second difference over n squared
        float segments = MathF.Ceiling(MathF.Sqrt(0.75f * bend / tolerance));
        if (!float.IsFinite(segments))
            return Rings;
        return System.Math.Clamp((int)segments + 1, 2, Rings);
    }

    // four control points, leaves and arrives along +X reaching further the further apart the ends are. straight = a line
    public static void ControlPoints(in ScriptWireCurve wire, out float3 p0, out float3 p1, out float3 p2, out float3 p3)
    {
        p0 = Finite(wire.From);
        p3 = Finite(wire.To);
        if (wire.Straight)
        {
            p1 = float3.Lerp(p0, p3, 1f / 3f);
            p2 = float3.Lerp(p0, p3, 2f / 3f);
            return;
        }
        var leaving = Way(wire.FromWay);
        var arriving = Way(wire.ToWay);
        float size = wire.Size;
        p1 = p0 + leaving * MathF.Max(0.03f * size, MathF.Abs(float3.Dot(p3 - p0, leaving)) * 0.5f + 0.02f * size);
        p2 = p3 - arriving * MathF.Max(0.03f * size, MathF.Abs(float3.Dot(p3 - p0, arriving)) * 0.5f + 0.02f * size);
    }

    private static float3 Way(in float3 way) => way.LengthSquared > 1e-8f ? way.Normalized : float3.Right;

    // t = 0 at the output end, 1 at the input end
    public static float3 PointOn(in ScriptWireCurve wire, float t)
    {
        ControlPoints(wire, out var p0, out var p1, out var p2, out var p3);
        return Bezier(p0, p1, p2, p3, System.Math.Clamp(t, 0f, 1f));
    }

    private static void BuildWire(PhosMesh mesh, PhosTriangleSubmesh submesh, in ScriptWireCurve wire, bool lengthwise, ref int vertex, ref int triangle)
    {
        ControlPoints(wire, out var p0, out var p1, out var p2, out var p3);
        Shape(wire, out int rings, out int sides);

        int first = vertex;
        float travelled = 0f;
        var previous = float3.Zero;
        for (int ring = 0; ring < rings; ring++)
        {
            float along = ring / (float)(rings - 1);
            float t = System.Math.Clamp(wire.Start + (wire.End - wire.Start) * along, 0f, 1f);
            var center = Bezier(p0, p1, p2, p3, t);
            if (ring > 0)
                travelled += (center - previous).Length;
            previous = center;
            var tangent = BezierTangent(p0, p1, p2, p3, t);
            Frame(tangent, out var normal, out var binormal);
            var tint = color.Lerp(wire.FromColor, wire.ToColor, t);
            float radius = Radius * wire.Width;
            if (wire.Pulse)
            {
                // envelope over the untrimmed segment so it eases in and out of the port, no shrinking to a dot at each end
                float phase = (t - wire.Start) / MathF.Max(0.0001f, wire.End - wire.Start);
                float glow = MathF.Sin(phase * MathF.PI);
                tint.a *= glow * glow;
                radius *= 1.05f + 0.3f * glow;
            }
            for (int side = 0; side < sides; side++)
            {
                float angle = MathF.PI * 2f * side / sides;
                var radial = normal * MathF.Cos(angle) + binormal * MathF.Sin(angle);
                mesh.RawPositions[vertex] = center + radial * radius;
                mesh.RawNormals[vertex] = radial;
                mesh.RawColors[vertex] = tint;
                if (lengthwise)
                    mesh.RawUV0s[vertex] = new float2(travelled / StreamSpacing, side / (float)sides);
                vertex++;
            }
        }

        for (int ring = 0; ring < rings - 1; ring++)
        {
            int row = first + ring * sides;
            int next = row + sides;
            for (int side = 0; side < sides; side++)
            {
                int nextSide = (side + 1) % sides;
                submesh.SetTriangle(triangle++, row + side, next + side, row + nextSide);
                submesh.SetTriangle(triangle++, row + nextSide, next + side, next + nextSide);
            }
        }
    }

    private static float3 Bezier(in float3 p0, in float3 p1, in float3 p2, in float3 p3, float t)
    {
        float u = 1f - t;
        return p0 * (u * u * u) + p1 * (3f * u * u * t) + p2 * (3f * u * t * t) + p3 * (t * t * t);
    }

    private static float3 BezierTangent(in float3 p0, in float3 p1, in float3 p2, in float3 p3, float t)
    {
        float u = 1f - t;
        var d = (p1 - p0) * (3f * u * u) + (p2 - p1) * (6f * u * t) + (p3 - p2) * (3f * t * t);
        return d.LengthSquared > 1e-12f ? d.Normalized : float3.Right;
    }

    private static void Frame(in float3 tangent, out float3 normal, out float3 binormal)
    {
        var up = MathF.Abs(float3.Dot(tangent, float3.Forward)) > 0.95f ? float3.Up : float3.Forward;
        normal = float3.Cross(up, tangent);
        normal = normal.LengthSquared > 1e-12f ? normal.Normalized : float3.Up;
        binormal = float3.Cross(tangent, normal);
        binormal = binormal.LengthSquared > 1e-12f ? binormal.Normalized : float3.Forward;
    }

    private static float3 Finite(in float3 value)
        => new(float.IsFinite(value.x) ? value.x : 0f, float.IsFinite(value.y) ? value.y : 0f, float.IsFinite(value.z) ? value.z : 0f);
}
