// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Math;
using Lumora.Core.Phos;
using Lumora.Script;

namespace Helio.UI;

// degrees, 0 = right, clockwise same as ContextMenuPage.LayoutItems, radii in canvas units from the rect center
// strips share seam vertices cause overlapping bands leave shitty T-junction cracks. chord under 1/20 canvas unit -xlinka
[ComponentCategory("UI/Helio/Graphics")]
public sealed class ArcSegment : Graphic
{
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> AngleStart;
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> ArcLength;
    public readonly Sync<float> InnerRadius;
    public readonly Sync<float> OuterRadius;
    public readonly Sync<color> Tint;
    public readonly Sync<color> OutlineColor;
    public readonly Sync<float> OutlineThickness;
    // canvas units, 0 = as sharp as the outline allows
    public readonly Sync<float> CornerRadius;
    // canvas units. soft band outside the edge so it fades out and doesn't stair-step, most of what reads clean at a distance
    public readonly Sync<float> EdgeSoftness;
    // radii as shares of half the rect's shorter side, not canvas units, so the ring scales with its rect
    public readonly Sync<bool> RadiiFromRect;
    [OldName("InteractionTarget")]
    public readonly Sync<bool> HitTarget;

    private const float MaxChordError = 0.05f;

    private float _angleStart;
    private float _arcLength;
    private float _innerRadius;
    private float _outerRadius;
    private color _tint;
    private color _outlineColor;
    private float _outlineThickness;
    private float _cornerRadius;
    private float _edgeSoftness;
    private float _innerSetting;
    private float _outerSetting;
    private bool _radiiFromRect;

    [ThreadStatic] private static List<float2>? _outerChain;
    [ThreadStatic] private static List<float2>? _outerNormals;
    [ThreadStatic] private static List<float2>? _innerChain;
    [ThreadStatic] private static List<float2>? _innerNormals;

    public ArcSegment()
    {
        AngleStart = new Sync<float>(this, 0f);
        ArcLength = new Sync<float>(this, 90f);
        InnerRadius = new Sync<float>(this, 55f);
        OuterRadius = new Sync<float>(this, 135f);
        Tint = new Sync<color>(this, color.White);
        OutlineColor = new Sync<color>(this, new color(0.45f, 0.45f, 0.45f, 1f));
        OutlineThickness = new Sync<float>(this, 3f);
        CornerRadius = new Sync<float>(this, 0f);
        EdgeSoftness = new Sync<float>(this, 0.75f);
        RadiiFromRect = new Sync<bool>(this, false);
        HitTarget = new Sync<bool>(this, true);
    }

    public override bool NeedsMeshPrep => false;

    protected override void MarkRectDirty(RectTransform rect)
    {
        rect.MarkGraphicDirty();
    }

    public override void SnapshotState()
    {
        _angleStart = AngleStart.Value;
        _arcLength = ArcLength.Value;
        _innerSetting = InnerRadius.Value;
        _outerSetting = OuterRadius.Value;
        _radiiFromRect = RadiiFromRect.Value;
        _innerRadius = _innerSetting;
        _outerRadius = _outerSetting;
        _tint = Tint.Value;
        _outlineColor = OutlineColor.Value;
        _outlineThickness = OutlineThickness.Value;
        _cornerRadius = CornerRadius.Value;
        _edgeSoftness = EdgeSoftness.Value;
    }

    // without a box every arc gets a surface of its own, and a canvas drawn on top has twelve priorities for all of them.
    // the thirteenth is drawn in whatever order godot likes - xlinka
    public override Rect? MeasureBounds()
    {
        if (RectTransform is not { } rectTransform)
            return null;
        var rect = rectTransform.ArrangedRect;
        ResolveRadii(in rect);
        var center = new float2(rect.xMin + rect.width * 0.5f, rect.yMin + rect.height * 0.5f);
        float outer = MathF.Max(_outerRadius, 0f);
        float inner = System.Math.Clamp(_innerRadius, 0f, outer);
        float soft = MathF.Max(_edgeSoftness, 0f);
        var min = new float2(float.MaxValue, float.MaxValue);
        var max = new float2(float.MinValue, float.MinValue);
        void Reach(in float2 at)
        {
            min = new float2(MathF.Min(min.x, at.x), MathF.Min(min.y, at.y));
            max = new float2(MathF.Max(max.x, at.x), MathF.Max(max.y, at.y));
        }
        float length = System.Math.Clamp(_arcLength, 0f, 360f);
        foreach (float end in stackalloc[] { _angleStart, _angleStart + length })
        {
            Reach(Direction(end) * inner);
            Reach(Direction(end) * outer);
        }
        for (float quarter = MathF.Ceiling(_angleStart / 90f) * 90f; quarter <= _angleStart + length; quarter += 90f)
            Reach(Direction(quarter) * outer);
        var pad = new float2(soft, soft);
        return Rect.FromMinMax(center + min - pad, center + max + pad);
    }

    public override void EmitGeometry(DrawBatch.RenderData renderData)
    {
        var rectTransform = RectTransform;
        if (rectTransform == null || _arcLength <= 0f)
            return;

        var rect = rectTransform.ArrangedRect;
        ResolveRadii(in rect);
        if (_outerRadius <= _innerRadius)
            return;
        float2 center = new float2(rect.xMin + rect.width * 0.5f, rect.yMin + rect.height * 0.5f);

        var mesh = renderData.Mesh;
        mesh.HasColors = true;
        mesh.SetHasUV(0, true);
        var submesh = renderData.GetSubmesh((IAssetProvider<MaterialAsset>?)null);

        float innerRadius = MathF.Max(_innerRadius, 0f);
        float band = _outerRadius - innerRadius;
        bool outlined = _outlineThickness > 0f && _outlineColor.a > 0f;
        float thickness = outlined ? MathF.Min(_outlineThickness, band * 0.4f) : 0f;
        float soft = MathF.Max(_edgeSoftness, 0f);
        var edgeColor = outlined ? _outlineColor : _tint;

        if (_arcLength >= 359.9f)
        {
            EmitRing(mesh, submesh, center, innerRadius, _outerRadius, thickness, soft, edgeColor);
            return;
        }

        BuildContour(center, innerRadius, thickness);
        EmitShape(mesh, submesh, thickness, soft, edgeColor);
    }

    private void BuildContour(in float2 center, float innerRadius, float thickness)
    {
        var outer = _outerChain ??= new List<float2>();
        var outerNormals = _outerNormals ??= new List<float2>();
        var inner = _innerChain ??= new List<float2>();
        var innerNormals = _innerNormals ??= new List<float2>();
        outer.Clear();
        outerNormals.Clear();
        inner.Clear();
        innerNormals.Clear();

        float a0 = _angleStart;
        float a1 = _angleStart + _arcLength;
        float band = _outerRadius - innerRadius;

        // rounding cant be tighter than the outline or the inset corner turns inside out, and cant be wider than the
        // slice has room for at its inner edge
        float radius = MathF.Max(_cornerRadius, thickness);
        radius = MathF.Min(radius, band * 0.45f);
        float room = MathF.Sin(MathF.Min(_arcLength * 0.45f, 89f) * (MathF.PI / 180f));
        float innerRadiusCorner = innerRadius > 0f ? MathF.Min(radius, room * innerRadius / MathF.Max(1f - room, 1e-3f)) : 0f;
        innerRadiusCorner = MathF.Max(innerRadiusCorner, MathF.Min(thickness, radius));
        float outerRadiusCorner = radius;

        // corner centres sit on the circle a corner radius in from each arc, turned in from each edge by exactly the
        // angle that puts them a corner radius off it
        float innerRing = innerRadius + innerRadiusCorner;
        float outerRing = _outerRadius - outerRadiusCorner;
        float innerInset = innerRing > 1e-4f ? MathF.Asin(MathF.Min(innerRadiusCorner / innerRing, 1f)) * (180f / MathF.PI) : 0f;
        float outerInset = outerRing > 1e-4f ? MathF.Asin(MathF.Min(outerRadiusCorner / outerRing, 1f)) * (180f / MathF.PI) : 0f;

        float2 startDir = Direction(a0);
        float2 endDir = Direction(a1);
        float2 middleDir = Direction((a0 + a1) * 0.5f);
        float2 startNormal = OutwardEdgeNormal(startDir, middleDir);
        float2 endNormal = OutwardEdgeNormal(endDir, middleDir);

        int cornerSteps = Steps(90f, MathF.Max(outerRadiusCorner, innerRadiusCorner));
        int arcSteps = Steps(_arcLength, _outerRadius);
        float midRadius = (innerRadius + _outerRadius) * 0.5f;

        // outer chain, start edge middle -> corner, then corner, outer arc, corner, end edge corner -> middle
        Add(outer, outerNormals, center + startDir * midRadius, startNormal);
        AddCorner(outer, outerNormals, center, a0 + outerInset, outerRing, outerRadiusCorner, startDir, startNormal, outwardArc: true, cornerSteps, atStart: true);
        AddArc(outer, outerNormals, center, a0 + outerInset, a1 - outerInset, _outerRadius, outward: true, arcSteps);
        AddCorner(outer, outerNormals, center, a1 - outerInset, outerRing, outerRadiusCorner, endDir, endNormal, outwardArc: true, cornerSteps, atStart: false);
        Add(outer, outerNormals, center + endDir * midRadius, endNormal);

        Add(inner, innerNormals, center + startDir * midRadius, startNormal);
        AddCorner(inner, innerNormals, center, a0 + innerInset, innerRing, innerRadiusCorner, startDir, startNormal, outwardArc: false, cornerSteps, atStart: true);
        AddArc(inner, innerNormals, center, a0 + innerInset, a1 - innerInset, innerRadius, outward: false, arcSteps);
        AddCorner(inner, innerNormals, center, a1 - innerInset, innerRing, innerRadiusCorner, endDir, endNormal, outwardArc: false, cornerSteps, atStart: false);
        Add(inner, innerNormals, center + endDir * midRadius, endNormal);
    }

    private void EmitShape(PhosMesh mesh, PhosTriangleSubmesh submesh, float thickness, float soft, in color edgeColor)
    {
        var outer = _outerChain!;
        var outerNormals = _outerNormals!;
        var inner = _innerChain!;
        var innerNormals = _innerNormals!;
        int count = outer.Count;

        int fillOuter = AddRow(mesh, outer, outerNormals, -thickness, _tint);
        int fillInner = AddRow(mesh, inner, innerNormals, -thickness, _tint);
        for (int i = 0; i < count - 1; i++)
            AddQuad(mesh, submesh, fillInner + i, fillOuter + i, fillOuter + i + 1, fillInner + i + 1);

        // closed outline, outer chain forward then inner chain back, one loop of rings
        int loopCount = count * 2;
        var loop = new float2[loopCount];
        var loopNormals = new float2[loopCount];
        for (int i = 0; i < count; i++)
        {
            loop[i] = outer[i];
            loopNormals[i] = outerNormals[i];
            loop[count + i] = inner[count - 1 - i];
            loopNormals[count + i] = innerNormals[count - 1 - i];
        }

        if (thickness > 0f)
        {
            int inset = AddRow(mesh, loop, loopNormals, -thickness, edgeColor);
            int edge = AddRow(mesh, loop, loopNormals, 0f, edgeColor);
            AddLoopStrip(mesh, submesh, inset, edge, loopCount);
        }
        if (soft > 0f)
        {
            int edge = AddRow(mesh, loop, loopNormals, 0f, edgeColor);
            var clear = new color(edgeColor.r, edgeColor.g, edgeColor.b, 0f);
            int fade = AddRow(mesh, loop, loopNormals, soft, clear);
            AddLoopStrip(mesh, submesh, edge, fade, loopCount);
        }
    }

    // full ring or disc, concentric circles on one set of angles
    private void EmitRing(PhosMesh mesh, PhosTriangleSubmesh submesh, in float2 center, float innerRadius, float outerRadius,
        float thickness, float soft, in color edgeColor)
    {
        int steps = Steps(360f, outerRadius + soft);
        bool disc = innerRadius <= 1e-3f;
        var clear = new color(edgeColor.r, edgeColor.g, edgeColor.b, 0f);

        int outerFill = AddCircle(mesh, center, outerRadius - thickness, steps, _tint);
        if (disc)
        {
            int middle = mesh.VertexCount;
            mesh.IncreaseVertexCount(1);
            SetVertex(mesh, middle, center, _tint);
            for (int i = 0; i < steps; i++)
                AddTriangle(mesh, submesh, middle, outerFill + i, outerFill + (i + 1) % steps);
        }
        else
        {
            int innerFill = AddCircle(mesh, center, innerRadius + thickness, steps, _tint);
            AddRingStrip(mesh, submesh, innerFill, outerFill, steps);
        }

        if (thickness > 0f)
        {
            AddRingStrip(mesh, submesh, AddCircle(mesh, center, outerRadius - thickness, steps, edgeColor),
                AddCircle(mesh, center, outerRadius, steps, edgeColor), steps);
            if (!disc)
                AddRingStrip(mesh, submesh, AddCircle(mesh, center, innerRadius, steps, edgeColor),
                    AddCircle(mesh, center, innerRadius + thickness, steps, edgeColor), steps);
        }
        if (soft > 0f)
        {
            AddRingStrip(mesh, submesh, AddCircle(mesh, center, outerRadius, steps, edgeColor),
                AddCircle(mesh, center, outerRadius + soft, steps, clear), steps);
            if (!disc && innerRadius > soft)
                AddRingStrip(mesh, submesh, AddCircle(mesh, center, innerRadius - soft, steps, clear),
                    AddCircle(mesh, center, innerRadius, steps, edgeColor), steps);
        }
    }

    // steps for a turn of degrees at radius that keep every chord within MaxChordError of the circle
    private static int Steps(float degrees, float radius)
    {
        if (radius <= MaxChordError * 2f)
            return System.Math.Max(2, (int)MathF.Ceiling(degrees / 30f));
        float stepRadians = 2f * MathF.Acos(1f - MaxChordError / radius);
        float stepDegrees = MathF.Max(stepRadians * (180f / MathF.PI), 0.5f);
        return System.Math.Clamp((int)MathF.Ceiling(degrees / stepDegrees), 2, 720);
    }

    // clockwise screen convention, +angle goes down-screen
    private static float2 Direction(float degrees)
    {
        float rad = degrees * (MathF.PI / 180f);
        return new float2(MathF.Cos(rad), -MathF.Sin(rad));
    }

    private static float2 OutwardEdgeNormal(in float2 edgeDir, in float2 middleDir)
    {
        var normal = new float2(-edgeDir.y, edgeDir.x);
        return normal.x * middleDir.x + normal.y * middleDir.y > 0f ? new float2(-normal.x, -normal.y) : normal;
    }

    private static void Add(List<float2> points, List<float2> normals, in float2 point, in float2 normal)
    {
        points.Add(point);
        normals.Add(normal);
    }

    // corner from the foot on the edge round to the touch point on the arc when atStart, or back
    // circle centred on ring at centreAngle, outward directions run from the edge normal to the arc normal the short way round
    private static void AddCorner(List<float2> points, List<float2> normals, in float2 center, float centreAngle, float ring,
        float radius, in float2 edgeDir, in float2 edgeNormal, bool outwardArc, int steps, bool atStart)
    {
        float2 radial = Direction(centreAngle);
        float2 corner = center + radial * ring;
        float2 arcNormal = outwardArc ? radial : new float2(-radial.x, -radial.y);
        float from = MathF.Atan2(edgeNormal.y, edgeNormal.x);
        float to = MathF.Atan2(arcNormal.y, arcNormal.x);
        float sweep = to - from;
        while (sweep > MathF.PI) sweep -= 2f * MathF.PI;
        while (sweep < -MathF.PI) sweep += 2f * MathF.PI;

        for (int i = 0; i <= steps; i++)
        {
            float t = atStart ? i / (float)steps : 1f - i / (float)steps;
            float angle = from + sweep * t;
            var normal = new float2(MathF.Cos(angle), MathF.Sin(angle));
            Add(points, normals, corner + normal * radius, normal);
        }
    }

    private static void AddArc(List<float2> points, List<float2> normals, in float2 center, float fromDegrees, float toDegrees,
        float radius, bool outward, int steps)
    {
        // end points belong to the corners on either side
        for (int i = 1; i < steps; i++)
        {
            var dir = Direction(fromDegrees + (toDegrees - fromDegrees) * (i / (float)steps));
            Add(points, normals, center + dir * radius, outward ? dir : new float2(-dir.x, -dir.y));
        }
    }

    private static int AddRow(PhosMesh mesh, IReadOnlyList<float2> points, IReadOnlyList<float2> normals, float offset, in color tint)
    {
        int first = mesh.VertexCount;
        mesh.IncreaseVertexCount(points.Count);
        for (int i = 0; i < points.Count; i++)
            SetVertex(mesh, first + i, points[i] + normals[i] * offset, tint);
        return first;
    }

    private static int AddCircle(PhosMesh mesh, in float2 center, float radius, int steps, in color tint)
    {
        int first = mesh.VertexCount;
        mesh.IncreaseVertexCount(steps);
        for (int i = 0; i < steps; i++)
            SetVertex(mesh, first + i, center + Direction(360f * i / steps) * radius, tint);
        return first;
    }

    private static void SetVertex(PhosMesh mesh, int index, in float2 position, in color tint)
    {
        mesh.RawPositions[index] = new float3(position.x, position.y, 0f);
        mesh.RawColors[index] = tint;
        mesh.SetUV(0, index, float2.Zero);
    }

    private static void AddLoopStrip(PhosMesh mesh, PhosTriangleSubmesh submesh, int a, int b, int count)
    {
        for (int i = 0; i < count; i++)
        {
            int next = (i + 1) % count;
            AddQuad(mesh, submesh, a + i, b + i, b + next, a + next);
        }
    }

    private static void AddRingStrip(PhosMesh mesh, PhosTriangleSubmesh submesh, int a, int b, int steps)
        => AddLoopStrip(mesh, submesh, a, b, steps);

    private static void AddQuad(PhosMesh mesh, PhosTriangleSubmesh submesh, int a, int b, int c, int d)
    {
        AddTriangle(mesh, submesh, a, b, c);
        AddTriangle(mesh, submesh, a, c, d);
    }

    // every triangle wound CCW in canvas space the way the canvas faces, a culled canvas drops the other winding.
    // collapsed ones where two chains meet mid-edge get dropped
    private static void AddTriangle(PhosMesh mesh, PhosTriangleSubmesh submesh, int a, int b, int c)
    {
        var pa = mesh.RawPositions[a];
        var pb = mesh.RawPositions[b];
        var pc = mesh.RawPositions[c];
        float cross = (pb.x - pa.x) * (pc.y - pa.y) - (pb.y - pa.y) * (pc.x - pa.x);
        if (MathF.Abs(cross) < 1e-7f)
            return;
        if (cross > 0f)
            submesh.AddTriangle(a, b, c);
        else
            submesh.AddTriangle(a, c, b);
    }

    private void ResolveRadii(in Rect rect)
    {
        if (!_radiiFromRect)
        {
            _innerRadius = _innerSetting;
            _outerRadius = _outerSetting;
            return;
        }
        float half = MathF.Min(rect.width, rect.height) * 0.5f;
        _innerRadius = _innerSetting * half;
        _outerRadius = _outerSetting * half;
    }

    public override bool HitsPoint(in float2 point)
    {
        var rectTransform = RectTransform;
        if (!HitTarget.Value || rectTransform == null)
            return false;

        var rect = rectTransform.ArrangedRect;
        ResolveRadii(in rect);
        float dx = point.x - (rect.xMin + rect.width * 0.5f);
        float dy = point.y - (rect.yMin + rect.height * 0.5f);
        return Covers(dx, dy, _angleStart, _arcLength, _innerRadius, _outerRadius);
    }

    internal static bool Covers(float dx, float dy, float start, float length, float inner, float outer)
    {
        float distance = MathF.Sqrt(dx * dx + dy * dy);
        if (distance < inner || distance > outer)
            return false;

        // invert dy to match the clockwise convention
        float angle = MathF.Atan2(-dy, dx) * (180f / MathF.PI);
        float relative = angle - start;
        relative -= MathF.Floor(relative / 360f) * 360f;
        return relative <= length;
    }
}
