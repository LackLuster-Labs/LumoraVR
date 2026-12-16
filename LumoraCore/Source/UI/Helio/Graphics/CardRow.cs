// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core;
using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Helio.UI;

// one row of a card. rounded corners where the card ends, square with a hairline on top where another row carries on
// ListingView says which, see ListingRowTemplate.Joined - xlinka
[ComponentCategory("UI/Helio/Graphics")]
public sealed class CardRow : Graphic
{
    private const int CornerSteps = 5;

    public readonly Sync<color> Color;
    public readonly Sync<color> RimColor;
    public readonly Sync<color> RuleColor;
    public readonly Sync<float> CornerRadius;
    public readonly Sync<bool> Top;
    public readonly Sync<bool> Bottom;
    public readonly Sync<bool> Rule;
    // 0..1 mix toward GlowColor
    public readonly Sync<float> Glow;
    public readonly Sync<color> GlowColor;

    private color _fill;
    private color _rim;
    private color _rule;
    private float _radius;
    private bool _top;
    private bool _bottom;
    private bool _ruled;

    public CardRow()
    {
        Color = new Sync<color>(this, color.White);
        RimColor = new Sync<color>(this, color.Transparent);
        RuleColor = new Sync<color>(this, color.Transparent);
        CornerRadius = new Sync<float>(this, 12f);
        Top = new Sync<bool>(this, true);
        Bottom = new Sync<bool>(this, true);
        Rule = new Sync<bool>(this, true);
        Glow = new Sync<float>(this, 0f);
        GlowColor = new Sync<color>(this, color.White);
    }

    public override bool NeedsMeshPrep => false;

    public override bool TrimsGeometryToClip => true;

    public override Rect? MeasureBounds() => RectTransform?.ArrangedRect;

    protected override void MarkRectDirty(RectTransform rect) => rect.MarkGraphicDirty();

    public void SetEdges(bool top, bool bottom, bool rule)
    {
        if (Top.Value != top)
            Top.Value = top;
        if (Bottom.Value != bottom)
            Bottom.Value = bottom;
        if (Rule.Value != rule)
            Rule.Value = rule;
    }

    public override void SnapshotState()
    {
        float glow = System.Math.Clamp(Glow.Value, 0f, 1f);
        _fill = glow > 0f ? color.Lerp(Color.Value, GlowColor.Value, glow) : Color.Value;
        _rim = RimColor.Value;
        _rule = RuleColor.Value;
        _radius = CornerRadius.Value;
        _top = Top.Value;
        _bottom = Bottom.Value;
        _ruled = !_top && Rule.Value && _rule.a > 0f;
    }

    public override void EmitGeometry(DrawBatch.RenderData renderData)
    {
        if (RectTransform is not { } rectTransform)
            return;
        var rect = rectTransform.ArrangedRect;
        if (rect.IsEmpty)
            return;
        var clip = renderData.GeometryClipRect;
        if (clip.HasValue && !rect.Overlaps(clip.Value))
            return;

        var mesh = renderData.Mesh;
        mesh.HasColors = true;
        mesh.SetHasUV(0, true);
        var submesh = renderData.GetSubmesh(null);

        const float line = 1f;
        float rim = _rim.a > 0f ? line : 0f;
        float top = _top ? rim : _ruled ? line : 0f;
        float bottom = _bottom ? rim : 0f;
        float radius = System.Math.Clamp(_radius, 0f, MathF.Min(rect.width, rect.height) * 0.5f);
        var inner = Rect.FromMinMax(new float2(rect.xMin + rim, rect.yMin + bottom), new float2(rect.xMax - rim, rect.yMax - top));
        if (inner.IsEmpty)
            return;

        var edge = Outline(rect, radius);
        var body = Outline(inner, MathF.Max(0f, radius - rim));
        if (_fill.a > 0f)
            RoundedPanel.EmitPolygon(mesh, submesh, new List<float2>(body), _fill, clip);
        if (rim > 0f)
        {
            for (int i = 0; i < edge.Count; i++)
            {
                int next = (i + 1) % edge.Count;
                // no rim along a side the next row carries on from
                if (!_bottom && edge[i].y <= rect.yMin && edge[next].y <= rect.yMin || !_top && edge[i].y >= rect.yMax && edge[next].y >= rect.yMax)
                    continue;
                RoundedPanel.EmitPolygon(mesh, submesh, new List<float2>(4) { edge[i], edge[next], body[next], body[i] }, _rim, clip);
            }
        }
        if (_ruled)
        {
            RoundedPanel.EmitPolygon(mesh, submesh, new List<float2>(4)
            {
                new(rect.xMin + rim, rect.yMax - top), new(rect.xMax - rim, rect.yMax - top), new(rect.xMax - rim, rect.yMax), new(rect.xMin + rim, rect.yMax),
            }, _rule, clip);
        }
    }

    public override bool HitsPoint(in float2 point) => RectTransform?.ArrangedRect.Contains(point) == true;

    // counter clockwise from the bottom left, rounded only at the ends of the card
    private List<float2> Outline(in Rect rect, float radius)
    {
        var points = new List<float2>((CornerSteps + 1) * 4);
        Corner(points, rect.xMin, rect.yMin, 1f, 1f, _bottom ? radius : 0f, 180f);
        Corner(points, rect.xMax, rect.yMin, -1f, 1f, _bottom ? radius : 0f, 270f);
        Corner(points, rect.xMax, rect.yMax, -1f, -1f, _top ? radius : 0f, 0f);
        Corner(points, rect.xMin, rect.yMax, 1f, -1f, _top ? radius : 0f, 90f);
        return points;
    }

    private static void Corner(List<float2> points, float x, float y, float inX, float inY, float radius, float from)
    {
        if (radius <= 0f)
        {
            points.Add(new float2(x, y));
            return;
        }
        float cx = x + inX * radius, cy = y + inY * radius;
        for (int i = 0; i <= CornerSteps; i++)
        {
            float turn = (from + 90f * i / CornerSteps) * (MathF.PI / 180f);
            points.Add(new float2(cx + MathF.Cos(turn) * radius, cy + MathF.Sin(turn) * radius));
        }
    }
}
