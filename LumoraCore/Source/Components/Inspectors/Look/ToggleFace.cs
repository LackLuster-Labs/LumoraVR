// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

// one side of an inspector toggle. the box draws the off look, the check slot over it the on look and the checkbox
// shows that slot while ticked, so flipping writes nothing here. the shape sits in the middle of a rect that can be
// bigger, the whole rect takes the press
[ComponentCategory("Utility/Inspectors")]
public sealed class ToggleFace : Graphic
{
    public enum Kind
    {
        Switch,
        Tick,
    }

    public readonly Sync<Kind> Shape;
    public readonly Sync<bool> On;
    public readonly Sync<color> Tint;
    public readonly Sync<color> Rim;
    public readonly Sync<color> Mark;
    // canvas units
    public readonly Sync<float2> Size;

    private Kind _shape;
    private bool _on;
    private color _tint;
    private color _rim;
    private color _mark;
    private float2 _size;

    public ToggleFace()
    {
        Shape = new Sync<Kind>(this, Kind.Switch);
        On = new Sync<bool>(this, false);
        Tint = new Sync<color>(this, color.White);
        Rim = new Sync<color>(this, color.Transparent);
        Mark = new Sync<color>(this, color.White);
        Size = new Sync<float2>(this, new float2(38f, 21f));
    }

    public override bool NeedsMeshPrep => false;
    public override bool TrimsGeometryToClip => true;
    public override Rect? MeasureBounds() => RectTransform?.ArrangedRect;

    protected override void MarkRectDirty(RectTransform rect) => rect.MarkGraphicDirty();

    public override void SnapshotState()
    {
        _shape = Shape.Value;
        _on = On.Value;
        _tint = Tint.Value;
        _rim = Rim.Value;
        _mark = Mark.Value;
        _size = Size.Value;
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
        float width = MathF.Min(_size.x, rect.width), height = MathF.Min(_size.y, rect.height);
        if (width <= 0f || height <= 0f)
            return;
        var centre = rect.Center;
        var box = Rect.FromMinMax(centre - new float2(width, height) * 0.5f, centre + new float2(width, height) * 0.5f);
        var mesh = renderData.Mesh;
        var submesh = LookMesh.Surface(renderData);
        float radius = _shape == Kind.Switch ? height * 0.5f : MathF.Min(7f, height * 0.32f);
        const float rim = 1.5f;
        if (_rim.a > 0f)
        {
            LookMesh.Ring(mesh, submesh, box, radius, rim, _rim, clip);
            box = Rect.FromMinMax(new float2(box.xMin + rim, box.yMin + rim), new float2(box.xMax - rim, box.yMax - rim));
            radius = MathF.Max(0f, radius - rim);
        }
        LookMesh.Fill(mesh, submesh, box, radius, _tint, clip);

        if (_shape == Kind.Switch)
        {
            float knob = height - 6f;
            float x = _on ? box.xMax - 2f - knob : box.xMin + 2f;
            var dot = Rect.FromMinMax(new float2(x, centre.y - knob * 0.5f), new float2(x + knob, centre.y + knob * 0.5f));
            LookMesh.Fill(mesh, submesh, dot, knob * 0.5f, _mark, clip);
            return;
        }
        if (!_on)
            return;
        // the tick in a 24 unit box, scaled to the box
        float s = height / 24f;
        var a = centre + new float2(-5.5f, 0.5f) * s;
        var b = centre + new float2(-1.5f, -3.5f) * s;
        var c = centre + new float2(5.5f, 4f) * s;
        LookMesh.Stroke(mesh, submesh, a, b, 2.4f * s, _mark, clip);
        LookMesh.Stroke(mesh, submesh, b, c, 2.4f * s, _mark, clip);
    }

    public override bool HitsPoint(in float2 point) => RectTransform?.ArrangedRect.Contains(point) ?? false;
}
