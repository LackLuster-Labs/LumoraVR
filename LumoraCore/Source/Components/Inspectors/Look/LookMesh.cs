// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Lumora.Core.Components;

// shapes for the inspector graphics, every polygon trimmed to the clip like RoundedPanel so a row can ride its chunk
internal static class LookMesh
{
    // the surface an untextured Image draws to, so these shapes and plain images share one draw in a row
    public static PhosTriangleSubmesh Surface(DrawBatch.RenderData renderData)
        => renderData.GetSubmesh(null, null, DrawBatch.RenderData.ImageTexture);

    [ThreadStatic] private static List<(float2 At, color Ink)>? _a;
    [ThreadStatic] private static List<(float2 At, color Ink)>? _b;

    public static void Fill(PhosMesh mesh, PhosTriangleSubmesh submesh, in Rect rect, float radius, in color ink, Rect? clip)
    {
        if (ink.a <= 0f || rect.width <= 0f || rect.height <= 0f)
            return;
        RoundedPanel.EmitRoundedRect(mesh, submesh, rect, radius, ink, clip);
    }

    // a rounded outline, thickness units inside the rect, for a box with nothing or something see-through in it
    public static void Ring(PhosMesh mesh, PhosTriangleSubmesh submesh, in Rect rect, float radius, float thickness, in color ink, Rect? clip)
    {
        if (ink.a <= 0f || thickness <= 0f)
            return;
        radius = System.Math.Clamp(radius, 0f, MathF.Min(rect.width, rect.height) * 0.5f);
        var inner = Rect.FromMinMax(new float2(rect.xMin + thickness, rect.yMin + thickness), new float2(rect.xMax - thickness, rect.yMax - thickness));
        if (inner.width <= 0f || inner.height <= 0f)
        {
            Fill(mesh, submesh, rect, radius, ink, clip);
            return;
        }
        int steps = System.Math.Clamp((int)MathF.Ceiling(radius / 3f), 4, 16);
        var outside = RoundedPanel.RoundedPerimeter(rect, radius, steps);
        var inside = RoundedPanel.RoundedPerimeter(inner, MathF.Max(0f, radius - thickness), steps);
        for (int i = 0; i < inside.Count; i++)
        {
            int next = (i + 1) % inside.Count;
            Polygon(mesh, submesh, clip, (outside[i], ink), (outside[next], ink), (inside[next], ink), (inside[i], ink));
        }
    }

    // soft edge round a rounded rect, ink at the shape fading to nothing spread units out
    public static void Halo(PhosMesh mesh, PhosTriangleSubmesh submesh, in Rect shape, float radius, float spread, in color ink, Rect? clip)
    {
        if (ink.a <= 0f || spread <= 0f)
            return;
        radius = System.Math.Clamp(radius, 0f, MathF.Min(shape.width, shape.height) * 0.5f);
        var outer = Rect.FromMinMax(new float2(shape.xMin - spread, shape.yMin - spread), new float2(shape.xMax + spread, shape.yMax + spread));
        int steps = System.Math.Clamp((int)MathF.Ceiling((radius + spread) / 3f), 4, 16);
        var inside = RoundedPanel.RoundedPerimeter(shape, radius, steps);
        var outside = RoundedPanel.RoundedPerimeter(outer, radius + spread, steps);
        var clear = ink.WithAlpha(0f);
        for (int i = 0; i < inside.Count; i++)
        {
            int next = (i + 1) % inside.Count;
            Polygon(mesh, submesh, clip, (outside[i], clear), (outside[next], clear), (inside[next], ink), (inside[i], ink));
        }
    }

    // a stroke of width units from a to b with square ends
    public static void Stroke(PhosMesh mesh, PhosTriangleSubmesh submesh, float2 a, float2 b, float width, in color ink, Rect? clip)
    {
        var along = b - a;
        float length = MathF.Sqrt(along.x * along.x + along.y * along.y);
        if (length <= 0f || ink.a <= 0f)
            return;
        var d = along / length * (width * 0.5f);
        var n = new float2(-d.y, d.x);
        a -= d;
        b += d;
        Polygon(mesh, submesh, clip, (a - n, ink), (b - n, ink), (b + n, ink), (a + n, ink));
    }

    public static void Disc(PhosMesh mesh, PhosTriangleSubmesh submesh, float2 centre, float radius, in color ink, Rect? clip)
    {
        if (radius <= 0f || ink.a <= 0f)
            return;
        const int steps = 12;
        var points = new (float2, color)[steps];
        for (int i = 0; i < steps; i++)
        {
            float turn = i * (MathF.PI * 2f / steps);
            points[i] = (centre + new float2(MathF.Cos(turn), MathF.Sin(turn)) * radius, ink);
        }
        Polygon(mesh, submesh, clip, points);
    }

    // strokes through the points with round joins
    public static void Line(PhosMesh mesh, PhosTriangleSubmesh submesh, float width, in color ink, Rect? clip, params float2[] points)
    {
        for (int i = 0; i + 1 < points.Length; i++)
            Segment(mesh, submesh, points[i], points[i + 1], width, ink, clip);
        for (int i = 0; i < points.Length; i++)
            Disc(mesh, submesh, points[i], width * 0.5f, ink, clip);
    }

    private static void Segment(PhosMesh mesh, PhosTriangleSubmesh submesh, float2 a, float2 b, float width, in color ink, Rect? clip)
    {
        var along = b - a;
        float length = MathF.Sqrt(along.x * along.x + along.y * along.y);
        if (length <= 0f || ink.a <= 0f)
            return;
        var d = along / length * (width * 0.5f);
        var n = new float2(-d.y, d.x);
        Polygon(mesh, submesh, clip, (a - n, ink), (b - n, ink), (b + n, ink), (a + n, ink));
    }

    // convex, counter clockwise, fanned from its middle
    public static void Polygon(PhosMesh mesh, PhosTriangleSubmesh submesh, Rect? clip, params (float2 At, color Ink)[] points)
    {
        var pts = _a ??= new List<(float2, color)>(16);
        pts.Clear();
        pts.AddRange(points);
        if (clip is Rect c)
        {
            pts = Cut(pts, 0, c.xMin, true);
            pts = Cut(pts, 0, c.xMax, false);
            pts = Cut(pts, 1, c.yMin, true);
            pts = Cut(pts, 1, c.yMax, false);
        }
        int count = pts.Count;
        if (count < 3)
            return;
        var middle = float2.Zero;
        var mix = new color(0f, 0f, 0f, 0f);
        foreach (var (at, ink) in pts)
        {
            middle += at;
            mix = new color(mix.r + ink.r, mix.g + ink.g, mix.b + ink.b, mix.a + ink.a);
        }
        middle /= count;
        mix = new color(mix.r / count, mix.g / count, mix.b / count, mix.a / count);

        mesh.HasColors = true;
        mesh.SetHasUV(0, true);
        int first = mesh.VertexCount;
        mesh.IncreaseVertexCount(count + 1);
        mesh.RawPositions[first] = new float3(middle.x, middle.y, 0f);
        mesh.RawColors[first] = mix;
        mesh.SetUV(0, first, float2.Zero);
        for (int i = 0; i < count; i++)
        {
            mesh.RawPositions[first + 1 + i] = new float3(pts[i].At.x, pts[i].At.y, 0f);
            mesh.RawColors[first + 1 + i] = pts[i].Ink;
            mesh.SetUV(0, first + 1 + i, float2.Zero);
        }
        for (int i = 0; i < count; i++)
            submesh.AddTriangle(first, first + 1 + i, first + 1 + (i + 1) % count);
    }

    private static List<(float2 At, color Ink)> Cut(List<(float2 At, color Ink)> input, int axis, float edge, bool keepGreater)
    {
        var output = ReferenceEquals(input, _a) ? (_b ??= new List<(float2, color)>(16)) : _a!;
        output.Clear();
        if (input.Count == 0)
            return output;
        var previous = input[input.Count - 1];
        float before = (axis == 0 ? previous.At.x : previous.At.y) - edge;
        bool wasIn = keepGreater ? before >= 0f : before <= 0f;
        foreach (var current in input)
        {
            float now = (axis == 0 ? current.At.x : current.At.y) - edge;
            bool isIn = keepGreater ? now >= 0f : now <= 0f;
            if (isIn != wasIn)
            {
                float t = before / (before - now);
                output.Add((previous.At + (current.At - previous.At) * t, color.Lerp(previous.Ink, current.Ink, t)));
            }
            if (isIn)
                output.Add(current);
            previous = current;
            before = now;
            wasIn = isIn;
        }
        return output;
    }
}
