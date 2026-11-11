// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Simulation.Particles;

public enum ParticleSizeAxis
{
    X,
    Y,
    Z,
    Average,
    Max,
    Min,
}

public static class ParticleSizeAxisHelper
{
    public static float Resolve(in float3 size, ParticleSizeAxis axis) => axis switch
    {
        ParticleSizeAxis.X => size.x,
        ParticleSizeAxis.Y => size.y,
        ParticleSizeAxis.Z => size.z,
        ParticleSizeAxis.Max => MathF.Max(size.x, MathF.Max(size.y, size.z)),
        ParticleSizeAxis.Min => MathF.Min(size.x, MathF.Min(size.y, size.z)),
        _ => (size.x + size.y + size.z) * (1f / 3f),
    };
}

public enum StrandUVMode
{
    // U 0 to 1 across the whole strand, texture stretched end to end
    StretchAlongStrand,

    // U advances by world length so the texture repeats at a fixed size. TileLength on the output is one repeats world size
    TilePerSegment,
}

// sim never resolves this, no camera, it just carries the setting to the renderer
public enum StrandAlignment
{
    // each segment twists to face the viewer
    CameraFacing,

    // flat in the plane of its own direction and the reference up axis
    VelocityAligned,
}

// [Start, Start + Count). HEAD at Start, particle end of a trail, newest of a ribbon. run walks back in time
// Length = arc length of the raw control polyline in simulation space
public readonly struct StrandRange
{
    public readonly int Start;
    public readonly int Count;
    public readonly float Length;

    public StrandRange(int start, int count, float length)
    {
        Start = start;
        Count = count;
        Length = length;
    }
}

// simulation local space unless InWorld. arrays not spans, the render hook holds these between calls
// control points not vertices, feed through StrandSmoother -xlinka
public sealed class ParticleStrandOutput
{
    private readonly ParticleBuffer<StrandRange> _strands = new();
    private readonly ParticleBuffer<float3> _positions = new();
    private readonly ParticleBuffer<colorHDR> _colors = new();
    private readonly ParticleBuffer<float> _widths = new();

    public int StrandCount => _strands.Count;

    // valid entries in Positions, Colors, Widths
    public int PointCount => _positions.Count;

    // valid [0, StrandCount), the array is longer so dont read past the count
    public StrandRange[] Strands => _strands.Array;

    // valid [0, PointCount), indexed through a StrandRange
    public float3[] Positions => _positions.Array;

    public colorHDR[] Colors => _colors.Array;

    // world space diameter at that point with width over strand, inheritance and initializers already applied.
    // renderer offsets by half this
    public float[] Widths => _widths.Array;

    // bumped per published frame, a renderer that already drew this version can skip
    public int Version { get; internal set; }

    // true = Positions in world space and Widths in metres, trails laid in world while the particles ride their slot
    // false = simulation space and units like every other particle output
    public bool InWorld { get; internal set; }

    public StrandUVMode UVMode { get; internal set; }

    public StrandAlignment Alignment { get; internal set; }

    // VelocityAligned up axis, sim space. ignored when camera facing
    public float3 AlignmentUp { get; internal set; } = float3.Up;

    // world length of one texture repeat under TilePerSegment, ignored when stretching
    public float TileLength { get; internal set; } = 1f;

    // points the renderer expands each raw point into, 1 draws the raw polyline
    public int Smoothing { get; internal set; } = 1;

    internal void Begin()
    {
        _strands.Clear();
        _positions.Clear();
        _colors.Clear();
        _widths.Clear();
    }

    internal void ReservePoints(int count, out Span<float3> positions, out Span<colorHDR> colors, out Span<float> widths)
    {
        positions = _positions.IncreaseCount(count);
        colors = _colors.IncreaseCount(count);
        widths = _widths.IncreaseCount(count);
    }

    internal void AddStrand(int start, int count, float length)
        => _strands.IncreaseCount(1)[0] = new StrandRange(start, count, length);

    internal void EnsureCapacity(int strands, int points)
    {
        _strands.EnsureCapacity(strands);
        _positions.EnsureCapacity(points);
        _colors.EnsureCapacity(points);
        _widths.EnsureCapacity(points);
    }
}
