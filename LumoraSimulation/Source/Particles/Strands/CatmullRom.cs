// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Simulation.Particles;

public readonly struct StrandSample
{
    public readonly int Segment;
    public readonly float T;

    public StrandSample(int segment, float t)
    {
        Segment = segment;
        T = t;
    }
}

// Centripetal parameterization avoids the self-intersections uniform Catmull-Rom produces with unevenly spaced control points. - xlinka
public static class CatmullRom
{
    // knot exponent. 0.5 centripetal, 1 chordal, 0 uniform
    private const float Alpha = 0.5f;

    private const float Epsilon = 1e-7f;

    // segment p1 to p2, p0 and p3 are the neighbours. t is 0 at p1, 1 at p2
    public static float3 Evaluate(in float3 p0, in float3 p1, in float3 p2, in float3 p3, float t)
    {
        float t0 = 0f;
        float t1 = t0 + Knot(p0, p1);
        float t2 = t1 + Knot(p1, p2);
        float t3 = t2 + Knot(p2, p3);

        float x = t1 + (t2 - t1) * System.Math.Clamp(t, 0f, 1f);

        var a1 = Blend(p0, p1, t0, t1, x);
        var a2 = Blend(p1, p2, t1, t2, x);
        var a3 = Blend(p2, p3, t2, t3, x);
        var b1 = Blend(a1, a2, t0, t2, x);
        var b2 = Blend(a2, a3, t1, t3, x);
        return Blend(b1, b2, t1, t2, x);
    }

    // t 0 to 1. ends are mirrored so the first and last segments behave like any other
    public static float3 Evaluate(ReadOnlySpan<float3> control, int segment, float t)
        => new CatmullRomSegment(control, segment).Evaluate(t);

    internal static float Knot(in float3 a, in float3 b)
    {
        float distance = (b - a).Length;
        // a zero length knot span turns the Barry-Goldman ladder into 0/0. coincident points are normal, a stalled
        // particle re-lays its tip in place, so clamp dont reject
        return MathF.Max(MathF.Pow(distance, Alpha), Epsilon);
    }

    internal static float3 Blend(in float3 a, in float3 b, float ta, float tb, float x)
    {
        float span = tb - ta;
        if (span < Epsilon)
            return b;
        float u = (x - ta) / span;
        return a * (1f - u) + b * u;
    }
}

public readonly struct CatmullRomSegment
{
    private readonly float3 _p0, _p1, _p2, _p3;
    private readonly float _t1, _t2, _t3;
    private readonly byte _kind;

    private const byte Empty = 0;
    private const byte Single = 1;
    private const byte Straight = 2;
    private const byte Curve = 3;

    public CatmullRomSegment(ReadOnlySpan<float3> control, int segment)
    {
        _p0 = _p1 = _p2 = _p3 = float3.Zero;
        _t1 = _t2 = _t3 = 0f;
        if (control.Length == 0)
        {
            _kind = Empty;
            return;
        }
        if (control.Length == 1)
        {
            _p1 = control[0];
            _kind = Single;
            return;
        }

        int last = control.Length - 1;
        segment = System.Math.Clamp(segment, 0, last - 1);
        var p1 = control[segment];
        var p2 = control[segment + 1];
        _p1 = p1;
        _p2 = p2;

        // the spline over mirrored phantoms gives the same line through six divisions that can all go degenerate
        if (control.Length == 2)
        {
            _kind = Straight;
            return;
        }

        _p0 = segment > 0 ? control[segment - 1] : p1 + (p1 - p2);
        _p3 = segment + 2 <= last ? control[segment + 2] : p2 + (p2 - p1);
        float t0 = 0f;
        _t1 = t0 + CatmullRom.Knot(_p0, _p1);
        _t2 = _t1 + CatmullRom.Knot(_p1, _p2);
        _t3 = _t2 + CatmullRom.Knot(_p2, _p3);
        _kind = Curve;
    }

    public float3 Evaluate(float t)
    {
        switch (_kind)
        {
            case Empty:
                return float3.Zero;
            case Single:
                return _p1;
            case Straight:
                return float3.Lerp(_p1, _p2, System.Math.Clamp(t, 0f, 1f));
        }

        float t0 = 0f;
        float x = _t1 + (_t2 - _t1) * System.Math.Clamp(t, 0f, 1f);
        var a1 = CatmullRom.Blend(_p0, _p1, t0, _t1, x);
        var a2 = CatmullRom.Blend(_p1, _p2, _t1, _t2, x);
        var a3 = CatmullRom.Blend(_p2, _p3, _t2, _t3, x);
        var b1 = CatmullRom.Blend(a1, a2, t0, _t2, x);
        var b2 = CatmullRom.Blend(a2, a3, _t1, _t3, x);
        return CatmullRom.Blend(b1, b2, _t1, _t2, x);
    }
}

// not thread safe, one per consumer or one per worker -xlinka
public sealed class StrandSmoother
{
    private float[] _cumulative = System.Array.Empty<float>();
    private int _tableCount;

    // per control segment, for arc length. each step costs one spline evaluation
    public int FlattenSteps { get; set; } = 8;

    // smoothed arc length from the last Expand
    public float LastLength { get; private set; }

    public int Expand(ReadOnlySpan<float3> control, int outputCount, Span<float3> positions, Span<StrandSample> samples)
    {
        if (outputCount <= 0 || control.Length == 0)
        {
            LastLength = 0f;
            return 0;
        }

        int write = System.Math.Min(outputCount, System.Math.Min(positions.Length, samples.Length));
        if (write <= 0)
        {
            LastLength = 0f;
            return 0;
        }

        if (control.Length == 1)
        {
            LastLength = 0f;
            positions.Slice(0, write).Fill(control[0]);
            samples.Slice(0, write).Fill(new StrandSample(0, 0f));
            return write;
        }

        if (write == 1)
        {
            LastLength = 0f;
            positions[0] = control[0];
            samples[0] = new StrandSample(0, 0f);
            return 1;
        }

        int lastControl = control.Length - 1;

        if (control.Length == 2)
        {
            LastLength = (control[1] - control[0]).Length;
            float step = 1f / (write - 1);
            for (int i = 0; i < write; i++)
            {
                float t = i * step;
                positions[i] = float3.Lerp(control[0], control[1], t);
                samples[i] = new StrandSample(0, t);
            }
            positions[write - 1] = control[1];
            samples[write - 1] = new StrandSample(0, 1f);
            return write;
        }

        BuildArcTable(control);
        float total = LastLength;

        if (!(total > 1e-6f))
        {
            // all control points coincide. spread the samples over the parameter so the caller gets a proper run, not
            // a pile at index 0
            float step = lastControl / (float)(write - 1);
            for (int i = 0; i < write; i++)
            {
                float u = i * step;
                int segment = System.Math.Min((int)u, lastControl - 1);
                positions[i] = control[segment];
                samples[i] = new StrandSample(segment, u - segment);
            }
            positions[write - 1] = control[lastControl];
            samples[write - 1] = new StrandSample(lastControl - 1, 1f);
            return write;
        }

        int steps = System.Math.Max(1, FlattenSteps);
        float invSteps = 1f / steps;
        float lengthStep = total / (write - 1);
        int cursor = 0;

        positions[0] = control[0];
        samples[0] = new StrandSample(0, 0f);

        int built = -1;
        var curve = default(CatmullRomSegment);
        for (int i = 1; i < write - 1; i++)
        {
            float target = lengthStep * i;
            while (cursor + 1 < _tableCount - 1 && _cumulative[cursor + 1] < target)
                cursor++;

            float lo = _cumulative[cursor];
            float hi = _cumulative[cursor + 1];
            float span = hi - lo;
            float local = span > 1e-9f ? (target - lo) / span : 0f;

            // flattened index -> segment, t. steps per segment is constant so this is exact
            float flat = cursor + local;
            int segment = System.Math.Min((int)(flat * invSteps), lastControl - 1);
            float t = System.Math.Clamp(flat * invSteps - segment, 0f, 1f);

            if (segment != built)
            {
                curve = new CatmullRomSegment(control, segment);
                built = segment;
            }
            positions[i] = curve.Evaluate(t);
            samples[i] = new StrandSample(segment, t);
        }

        positions[write - 1] = control[lastControl];
        samples[write - 1] = new StrandSample(lastControl - 1, 1f);
        return write;
    }

    public int ExpandByParameter(ReadOnlySpan<float3> control, int outputCount, Span<float3> positions, Span<StrandSample> samples)
    {
        if (outputCount <= 0 || control.Length == 0)
            return 0;

        int write = System.Math.Min(outputCount, System.Math.Min(positions.Length, samples.Length));
        if (write <= 0)
            return 0;

        if (control.Length == 1)
        {
            positions.Slice(0, write).Fill(control[0]);
            samples.Slice(0, write).Fill(new StrandSample(0, 0f));
            return write;
        }

        if (write == 1)
        {
            positions[0] = control[0];
            samples[0] = new StrandSample(0, 0f);
            return 1;
        }

        int lastControl = control.Length - 1;
        float step = lastControl / (float)(write - 1);
        int built = -1;
        var curve = default(CatmullRomSegment);
        for (int i = 0; i < write; i++)
        {
            float u = i * step;
            int segment = System.Math.Min((int)u, lastControl - 1);
            float t = System.Math.Clamp(u - segment, 0f, 1f);
            if (segment != built)
            {
                curve = new CatmullRomSegment(control, segment);
                built = segment;
            }
            positions[i] = curve.Evaluate(t);
            samples[i] = new StrandSample(segment, t);
        }
        positions[write - 1] = control[lastControl];
        samples[write - 1] = new StrandSample(lastControl - 1, 1f);
        return write;
    }

    public static int VertexCount(int controlCount, int smoothing)
    {
        if (controlCount <= 1)
            return controlCount;
        return (controlCount - 1) * System.Math.Max(1, smoothing) + 1;
    }

    private void BuildArcTable(ReadOnlySpan<float3> control)
    {
        int segments = control.Length - 1;
        int steps = System.Math.Max(1, FlattenSteps);
        int required = segments * steps + 1;
        if (_cumulative.Length < required)
            _cumulative = new float[System.Math.Max(required, _cumulative.Length * 2)];

        _tableCount = required;
        _cumulative[0] = 0f;

        var previous = control[0];
        float accumulated = 0f;
        float invSteps = 1f / steps;
        int index = 1;

        for (int segment = 0; segment < segments; segment++)
        {
            var curve = new CatmullRomSegment(control, segment);
            for (int step = 1; step <= steps; step++)
            {
                var point = step == steps
                    ? control[segment + 1]
                    : curve.Evaluate(step * invSteps);
                accumulated += (point - previous).Length;
                _cumulative[index++] = accumulated;
                previous = point;
            }
        }

        LastLength = accumulated;
    }
}
