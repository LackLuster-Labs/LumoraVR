// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Sockets;

// the line a plug lies along, a cubic curve from its base out to a sockets entrance then straight on in. the shader
// does the exact same per vertex so keep the two in step or the readings and what people see drift apart - xlinka
public struct PlugPath
{
    public const int ArcSteps = 8;

    public float3 Origin;
    public float3 Forward;
    public float Length;
    public float3 Control1;
    public float3 Control2;
    public float3 Entry;
    public float3 Into;
    public float CurveLength;
    // curve t at 1/8 .. 8/8 of its length, the curve is nowhere near even speed once it bends
    public float4 ArcLow;
    public float4 ArcHigh;
    // 0 = rest shape untouched, 1 = lying on the path
    public float Weight;

    public readonly bool Bends => Weight > 0f;

    public static PlugPath Rest(in float3 origin, in float3 forward, float length) => new()
    {
        Origin = origin,
        Forward = forward,
        Length = length,
        Control1 = origin,
        Control2 = origin,
        Entry = origin,
        Into = forward,
        ArcLow = new float4(0.125f, 0.25f, 0.375f, 0.5f),
        ArcHigh = new float4(0.625f, 0.75f, 0.875f, 1f),
    };

    // controls a third of the way along each end, dead straight when the socket faces it head on
    public static PlugPath Toward(in float3 origin, in float3 forward, float length, in float3 entry, in float3 into, float weight)
    {
        var path = Rest(origin, forward, length);
        float reach = (entry - origin).Length / 3f;
        path.Control1 = origin + forward * reach;
        path.Control2 = entry - into * reach;
        path.Entry = entry;
        path.Into = into;
        path.Weight = System.Math.Clamp(weight, 0f, 1f);
        path.MeasureArc();
        return path;
    }

    private void MeasureArc()
    {
        const int steps = 64;
        Span<float> run = stackalloc float[steps + 1];
        var last = Origin;
        run[0] = 0f;
        for (int i = 1; i <= steps; i++)
        {
            var at = Curve(i / (float)steps);
            run[i] = run[i - 1] + (at - last).Length;
            last = at;
        }
        CurveLength = run[steps];
        Span<float> marks = stackalloc float[ArcSteps];
        int k = 1;
        for (int m = 0; m < ArcSteps; m++)
        {
            float want = CurveLength * (m + 1) / ArcSteps;
            while (k < steps && run[k] < want)
                k++;
            float span = run[k] - run[k - 1];
            float f = span > 1e-9f ? (want - run[k - 1]) / span : 0f;
            marks[m] = (k - 1 + System.Math.Clamp(f, 0f, 1f)) / steps;
        }
        marks[ArcSteps - 1] = 1f;
        ArcLow = new float4(marks[0], marks[1], marks[2], marks[3]);
        ArcHigh = new float4(marks[4], marks[5], marks[6], marks[7]);
    }

    public readonly float3 Curve(float t)
    {
        float u = 1f - t;
        return Origin * (u * u * u) + Control1 * (3f * u * u * t) + Control2 * (3f * u * t * t) + Entry * (t * t * t);
    }

    public readonly float3 CurveSlope(float t)
    {
        float u = 1f - t;
        return (Control1 - Origin) * (3f * u * u) + (Control2 - Control1) * (6f * u * t) + (Entry - Control2) * (3f * t * t);
    }

    public readonly float CurveT(float fraction)
    {
        float x = System.Math.Clamp(fraction, 0f, 1f) * ArcSteps;
        int i = System.Math.Min((int)MathF.Floor(x), ArcSteps - 1);
        float a = i == 0 ? 0f : Arc(i - 1);
        float b = Arc(i);
        return a + (b - a) * (x - i);
    }

    private readonly float Arc(int i) => i switch
    {
        0 => ArcLow.x,
        1 => ArcLow.y,
        2 => ArcLow.z,
        3 => ArcLow.w,
        4 => ArcHigh.x,
        5 => ArcHigh.y,
        6 => ArcHigh.z,
        _ => ArcHigh.w,
    };

    public readonly float3 Place(float z, out float3 heading)
    {
        if (z <= CurveLength && CurveLength > 1e-6f)
        {
            float t = CurveT(z / CurveLength);
            var slope = CurveSlope(t);
            float len = slope.Length;
            heading = len > 1e-6f ? slope / len : Forward;
            return Curve(t);
        }
        heading = Into;
        return Entry + Into * (z - CurveLength);
    }

    // where a point of the rest shape ends up, mask = how much of it belongs to the plug
    public readonly float3 Deform(in float3 point, float mask = 1f)
    {
        float w = Weight * mask;
        if (w <= 0f)
            return point;
        var rel = point - Origin;
        float z = float3.Dot(rel, Forward);
        if (z <= 0f)
            return point;
        var at = Place(z, out var heading);
        var moved = at + Turn(rel - Forward * z, Forward, heading);
        return point + (moved - point) * w;
    }

    public readonly float3 Tip => Deform(Origin + Forward * Length);

    // v turned by the shortest arc taking from onto to, both unit
    public static float3 Turn(in float3 v, in float3 from, in float3 to)
    {
        float c = float3.Dot(from, to);
        var axis = float3.Cross(from, to);
        float s = axis.Length;
        if (s < 1e-6f)
        {
            if (c > 0f)
                return v;
            // half turn, any axis across the line does
            var across = float3.Cross(from, MathF.Abs(from.x) < 0.9f ? float3.Right : float3.Up).Normalized;
            return across * (2f * float3.Dot(across, v)) - v;
        }
        axis /= s;
        return v * c + float3.Cross(axis, v) * s + axis * (float3.Dot(axis, v) * (1f - c));
    }
}
