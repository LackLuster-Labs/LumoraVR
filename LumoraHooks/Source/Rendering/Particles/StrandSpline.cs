// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Simulation.Particles;

namespace Lumora.Godot.Hooks.Particles;

// Centripetal Catmull-Rom sampled at equal arc-length intervals using an eight-step chord table. Matches StrandSmoother.Expand to float rounding; not thread-safe. - xlinka
public sealed class StrandSpline
{
    public const int FlattenSteps = 8;

    private const float KnotFloor = 1e-7f;

    private Cubic[] _cubics = System.Array.Empty<Cubic>();
    private float[] _knots = System.Array.Empty<float>();
    private float[] _cumulative = System.Array.Empty<float>();

    // arc length of the smoothed curve measured by the last Expand
    public float LastLength { get; private set; }

    private struct Cubic
    {
        public float3 A;
        public float3 B;
        public float3 C;
        public float3 D;

        public readonly float3 At(float t) => ((D * t + C) * t + B) * t + A;
    }

    // vertices Expand writes for a strand of this many control points at this smoothing
    public static int VertexCount(int controlCount, int smoothing)
    {
        if (controlCount <= 1)
            return controlCount;
        return (controlCount - 1) * System.Math.Max(1, smoothing) + 1;
    }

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

        float total = Fold(control);

        if (!(total > 1e-6f))
        {
            // every control point on top of every other, spread over the parameter so the run is still well formed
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

        const float invSteps = 1f / FlattenSteps;
        float lengthStep = total / (write - 1);
        int tableCount = lastControl * FlattenSteps + 1;
        int cursor = 0;
        var cumulative = _cumulative;
        var cubics = _cubics;

        positions[0] = control[0];
        samples[0] = new StrandSample(0, 0f);

        for (int i = 1; i < write - 1; i++)
        {
            float target = lengthStep * i;
            while (cursor + 1 < tableCount - 1 && cumulative[cursor + 1] < target)
                cursor++;

            float lo = cumulative[cursor];
            float hi = cumulative[cursor + 1];
            float span = hi - lo;
            float local = span > 1e-9f ? (target - lo) / span : 0f;

            // steps per segment is constant, so the flattened index maps straight back to (segment, t)
            float flat = cursor + local;
            int segment = System.Math.Min((int)(flat * invSteps), lastControl - 1);
            float t = System.Math.Clamp(flat * invSteps - segment, 0f, 1f);

            positions[i] = cubics[segment].At(t);
            samples[i] = new StrandSample(segment, t);
        }

        positions[write - 1] = control[lastControl];
        samples[write - 1] = new StrandSample(lastControl - 1, 1f);
        return write;
    }

    // the per segment cubics and the cumulative chord table, three or more control points
    private float Fold(ReadOnlySpan<float3> control)
    {
        int count = control.Length;
        int segments = count - 1;
        Reserve(segments);

        var knots = _knots;
        var cumulative = _cumulative;
        var cubics = _cubics;

        // the ends mirror their neighbour, so the first and last segments bend like the rest
        var head = control[0];
        var tail = control[count - 1];
        var before = head + (head - control[1]);
        var after = tail + (tail - control[count - 2]);

        knots[0] = Knot(before, head);
        for (int i = 0; i < segments; i++)
            knots[i + 1] = Knot(control[i], control[i + 1]);
        knots[count] = Knot(tail, after);

        const float invSteps = 1f / FlattenSteps;
        cumulative[0] = 0f;
        float accumulated = 0f;
        var previous = head;
        int index = 1;

        for (int s = 0; s < segments; s++)
        {
            var p1 = control[s];
            var p2 = control[s + 1];
            var p0 = s > 0 ? control[s - 1] : before;
            var p3 = s + 2 < count ? control[s + 2] : after;
            float d01 = knots[s];
            float d12 = knots[s + 1];
            float d23 = knots[s + 2];

            // the Barry-Goldman ladder over knots d01, d12, d23 is this Hermite segment, tangents scaled to t in 0..1
            var chord = p2 - p1;
            var m1 = (p1 - p0) * (d12 / d01) - (p2 - p0) * (d12 / (d01 + d12)) + chord;
            var m2 = chord - (p3 - p1) * (d12 / (d12 + d23)) + (p3 - p2) * (d12 / d23);

            ref var cubic = ref cubics[s];
            cubic.A = p1;
            cubic.B = m1;
            cubic.C = chord * 3f - m1 * 2f - m2;
            cubic.D = m1 + m2 - chord * 2f;

            for (int step = 1; step <= FlattenSteps; step++)
            {
                var point = step == FlattenSteps ? p2 : cubic.At(step * invSteps);
                accumulated += (point - previous).Length;
                cumulative[index++] = accumulated;
                previous = point;
            }
        }

        LastLength = accumulated;
        return accumulated;
    }

    // a zero knot span collapses the curve into 0/0 and coincident control points are normal, a stalled particle
    // re-lays its tip in place, so clamp dont reject
    private static float Knot(in float3 a, in float3 b) => MathF.Max(MathF.Sqrt((b - a).Length), KnotFloor);

    private void Reserve(int segments)
    {
        int table = segments * FlattenSteps + 1;
        if (_cumulative.Length < table)
            _cumulative = new float[System.Math.Max(table, _cumulative.Length * 2)];
        if (_cubics.Length < segments)
            _cubics = new Cubic[System.Math.Max(segments, _cubics.Length * 2)];
        if (_knots.Length < segments + 2)
            _knots = new float[System.Math.Max(segments + 2, _knots.Length * 2)];
    }
}
