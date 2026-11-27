// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Simulation.Particles;

namespace Lumora.Godot.Hooks.Particles;

public readonly struct StrandGeometryParams
{
    public readonly StrandUVMode UVMode;
    public readonly StrandAlignment Alignment;

    // band face normal under VelocityAligned, same space as the points. usually up, a tyre mark with world up lies
    // flat on the ground. not the offset direction, the offset is tangent x this -xlinka
    public readonly float3 AlignmentUp;

    public readonly float TileLength;
    public readonly int Smoothing;

    public StrandGeometryParams(StrandUVMode uvMode, StrandAlignment alignment, in float3 alignmentUp, float tileLength, int smoothing)
    {
        UVMode = uvMode;
        Alignment = alignment;
        AlignmentUp = alignmentUp;
        TileLength = tileLength;
        Smoothing = smoothing;
    }

    public static StrandGeometryParams From(ParticleStrandOutput output) => new(
        output.UVMode,
        output.Alignment,
        output.AlignmentUp,
        output.TileLength,
        output.Smoothing);
}

// where the builder puts what it makes. a struct implementation gets devirtualised by the JIT which is what lets the
// geometry go straight into the upload arrays without a staging copy. several threads write one sink at once, never
// the same index
public interface IStrandVertexSink
{
    void Vertex(int index, in float3 position, in colorHDR color, float u, float v);

    // ring vertices index (minus side, v 0) and index + 1 (plus side, v 1), one colour, one u
    void Ring(int index, in float3 minus, in float3 plus, in colorHDR color, float u);

    // position only, a vertex folded onto one point with its ring draws nothing and nothing reads its colour
    void Collapse(int index, in float3 position);
}

public struct StrandBounds
{
    public float3 Min;
    public float3 Max;
    public bool Any;

    public static StrandBounds Empty => new()
    {
        Min = new float3(float.MaxValue, float.MaxValue, float.MaxValue),
        Max = new float3(float.MinValue, float.MinValue, float.MinValue),
    };

    public void Add(in float3 p)
    {
        Any = true;
        Min.x = MathF.Min(Min.x, p.x);
        Min.y = MathF.Min(Min.y, p.y);
        Min.z = MathF.Min(Min.z, p.z);
        Max.x = MathF.Max(Max.x, p.x);
        Max.y = MathF.Max(Max.y, p.y);
        Max.z = MathF.Max(Max.z, p.z);
    }

    public void Add(in StrandBounds other)
    {
        if (!other.Any)
            return;
        Add(other.Min);
        Add(other.Max);
    }
}

// vertex 2r is the minus side of ring r, 2r+1 its plus side, and ring r is always joined to ring r+1 so the index
// buffer only changes with the capacity. a strand ends in a seam ring, its own last plus vertex then the next strands
// first minus vertex, so both triangles either side of it repeat a position and draw nothing. the last strands seam
// is its last plus vertex twice and every ring past it folds onto that point the same way -xlinka
// one per worker, the spline and the scratch are its own
public sealed class StrandGeometryBuilder
{
    // past this the spline is sampled finer than any strand needs and only the vertex count grows. the sim suggests
    // 1..32, this enforces it
    public const int MaxSmoothing = 32;

    private const float Epsilon = 1e-6f;

    private readonly StrandSpline _spline = new();
    private float3[] _points = System.Array.Empty<float3>();
    private StrandSample[] _samples = System.Array.Empty<StrandSample>();
    private float[] _arc = System.Array.Empty<float>();

    public static int Steps(int smoothing) => System.Math.Clamp(smoothing, 1, MaxSmoothing);

    // rings one strand draws, 0 for one that draws nothing. exactly what BuildStrand writes before its seam
    public static int RingsOf(in StrandRange range, int steps, int pointCount)
    {
        if (range.Count < 2 || range.Start < 0 || range.Start + range.Count > pointCount)
            return 0;
        return StrandSpline.VertexCount(range.Count, steps);
    }

    // rings `first` .. first + rings - 1, then the seam rings minus side. with a strand before it its own first minus
    // vertex also closes that strands seam. returns the last plus vertex where the batch folds the unused tail
    public float3 BuildStrand<TSink>(
        ReadOnlySpan<float3> positions,
        ReadOnlySpan<colorHDR> colors,
        ReadOnlySpan<float> widths,
        in StrandRange range,
        in StrandGeometryParams parameters,
        in float3 viewPosition,
        int first,
        int rings,
        bool hasPrevious,
        bool isLast,
        ref TSink sink,
        ref StrandBounds bounds)
        where TSink : IStrandVertexSink
    {
        int steps = Steps(parameters.Smoothing);
        float tileLength = parameters.TileLength > Epsilon ? parameters.TileLength : 1f;
        bool cameraFacing = parameters.Alignment == StrandAlignment.CameraFacing;
        bool stretch = parameters.UVMode == StrandUVMode.StretchAlongStrand;

        var up = parameters.AlignmentUp;
        if (up.LengthSquared < Epsilon)
            up = float3.Up;

        EnsureScratch(rings);
        var control = positions.Slice(range.Start, range.Count);
        int written = _spline.Expand(control, rings, _points, _samples);

        // smoothed polyline not the control polyline, the texture has to match whats drawn -xlinka
        float total = 0f;
        _arc[0] = 0f;
        for (int i = 1; i < written; i++)
        {
            total += (_points[i] - _points[i - 1]).Length;
            _arc[i] = total;
        }

        float inverseTotal = total > Epsilon ? 1f / total : 0f;
        var side = float3.Zero;
        bool haveSide = false;
        int vertex = first * 2;
        var lastPlus = written > 0 ? _points[0] : (range.Count > 0 ? control[0] : float3.Zero);
        var lastColor = colorHDR.White;
        float lastU = 0f;

        for (int i = 0; i < written; i++)
        {
            var point = _points[i];
            var tangent = i == 0
                ? _points[1] - _points[0]
                : (i == written - 1 ? _points[i] - _points[i - 1] : _points[i + 1] - _points[i - 1]);

            var reference = cameraFacing ? viewPosition - point : up;

            var offset = float3.Cross(tangent, reference);
            float offsetSquared = offset.LengthSquared;
            if (offsetSquared > Epsilon)
            {
                // one divide where Normalized takes three, well inside float range here so no fallback
                side = offset * (1f / MathF.Sqrt(offsetSquared));
                haveSide = true;
            }
            else if (!haveSide)
            {
                // first ring pointing straight at the viewer or along the up axis, any perpendicular works, the next
                // non-degenerate ring takes over and the seam is a vertex wide
                side = Perpendicular(tangent);
                haveSide = true;
            }

            var sample = _samples[i];
            int segment = System.Math.Clamp(sample.Segment, 0, range.Count - 2);
            float t = System.Math.Clamp(sample.T, 0f, 1f);
            int lo = range.Start + segment;
            int hi = lo + 1;

            float width = widths.Length > hi ? widths[lo] + (widths[hi] - widths[lo]) * t : 0f;
            var color = colors.Length > hi ? colorHDR.Lerp(colors[lo], colors[hi], t) : colorHDR.White;

            float half = width * 0.5f;
            float u = stretch ? _arc[i] * inverseTotal : _arc[i] / tileLength;

            var minus = point - side * half;
            var plus = point + side * half;
            sink.Ring(vertex, minus, plus, color, u);
            bounds.Add(minus);
            bounds.Add(plus);
            if (i == 0 && hasPrevious)
                sink.Vertex(vertex - 1, minus, color, u, 0f);
            vertex += 2;
            lastPlus = plus;
            lastColor = color;
            lastU = u;
        }

        // a spline that came in short keeps the layout, the missing rings sit on the last one and draw nothing
        for (int i = written; i < rings; i++)
        {
            sink.Collapse(vertex, lastPlus);
            sink.Collapse(vertex + 1, lastPlus);
            vertex += 2;
        }

        sink.Vertex(vertex, lastPlus, lastColor, lastU, 1f);
        if (isLast)
            sink.Vertex(vertex + 1, lastPlus, lastColor, lastU, 1f);
        return lastPlus;
    }

    private void EnsureScratch(int vertices)
    {
        if (_points.Length >= vertices)
            return;
        int size = System.Math.Max(vertices, _points.Length * 2);
        _points = new float3[size];
        _samples = new StrandSample[size];
        _arc = new float[size];
    }

    private static float3 Perpendicular(in float3 direction)
    {
        if (direction.LengthSquared < Epsilon)
            return float3.Right;
        var axis = MathF.Abs(direction.Normalized.y) < 0.9f ? float3.Up : float3.Right;
        var result = float3.Cross(direction, axis);
        return result.LengthSquared > Epsilon ? result.Normalized : float3.Right;
    }
}

// camera-facing strands depend on the viewer, gate on Version alone and a finished system freezes to the last
// viewpoint
// velocity-aligned strands only depend on Version -xlinka
public struct StrandRebuildGate
{
    // about 1 mm, below it the twist is under a pixel and a rebuild is wasted
    private const float ViewEpsilonSquared = 1e-6f;

    private int _version;
    private float3 _view;
    private bool _primed;

    public bool ShouldRebuild(int version, in float3 viewPosition, bool cameraFacing)
    {
        if (!_primed || version != _version)
        {
            _primed = true;
            _version = version;
            _view = viewPosition;
            return true;
        }

        if (!cameraFacing)
            return false;

        if ((viewPosition - _view).LengthSquared <= ViewEpsilonSquared)
            return false;

        _view = viewPosition;
        return true;
    }

    public void Reset()
    {
        _primed = false;
        _version = 0;
        _view = float3.Zero;
    }
}
