// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

// the small marks on inspector rows drawn as shapes, not pictures. a picture is a draw of its own in every row it
// sits in, these go in with the row's plain fills so a row costs what it did with text glyphs
[ComponentCategory("Utility/Inspectors")]
public sealed class LookGlyph : Graphic
{
    // append only, saved panels keep the number
    public enum Kind
    {
        Dots,
        Grip,
        ChevronRight,
        ChevronLeft,
        ChevronDown,
        ArrowUp,
        ArrowDown,
        Close,
        Plus,
        Trash,
        Copy,
        Cube,
        Lens,
    }

    public readonly Sync<Kind> Shape;
    public readonly Sync<color> Tint;
    // canvas units, the mark sits in the middle of the rect at this size
    public readonly Sync<float> Size;

    private Kind _shape;
    private color _tint;
    private float _size;

    public LookGlyph()
    {
        Shape = new Sync<Kind>(this, Kind.Dots);
        Tint = new Sync<color>(this, color.White);
        Size = new Sync<float>(this, 14f);
    }

    public override bool NeedsMeshPrep => false;
    public override bool TrimsGeometryToClip => true;
    public override Rect? MeasureBounds() => RectTransform?.ArrangedRect;

    protected override void MarkRectDirty(RectTransform rect) => rect.MarkGraphicDirty();

    public override void SnapshotState()
    {
        _shape = Shape.Value;
        _tint = Tint.Value;
        _size = Size.Value;
    }

    public override void EmitGeometry(DrawBatch.RenderData renderData)
    {
        if (RectTransform is not { } rectTransform || _tint.a <= 0f)
            return;
        var rect = rectTransform.ArrangedRect;
        if (rect.IsEmpty)
            return;
        var clip = renderData.GeometryClipRect;
        if (clip.HasValue && !rect.Overlaps(clip.Value))
            return;
        // drawn in a 24 unit box, y up, then scaled to the size and kept inside the rect
        float scale = MathF.Min(_size, MathF.Min(rect.width, rect.height)) / 24f;
        var mid = rect.Center;
        var mesh = renderData.Mesh;
        var surface = LookMesh.Surface(renderData);
        var ink = _tint;
        float w = 2.3f * scale;
        float2 P(float x, float y) => mid + new float2(x, y) * scale;
        void Line(params float2[] points) => LookMesh.Line(mesh, surface, w, ink, clip, points);
        void Dot(float x, float y, float r) => LookMesh.Disc(mesh, surface, P(x, y), r * scale, ink, clip);

        switch (_shape)
        {
            case Kind.Dots:
                Dot(-7f, 0f, 2.2f); Dot(0f, 0f, 2.2f); Dot(7f, 0f, 2.2f);
                break;
            case Kind.Grip:
                for (int row = -1; row <= 1; row++)
                {
                    Dot(-3.6f, row * 6.6f, 2f);
                    Dot(3.6f, row * 6.6f, 2f);
                }
                break;
            case Kind.ChevronRight:
                Line(P(-3f, 6.5f), P(3.5f, 0f), P(-3f, -6.5f));
                break;
            case Kind.ChevronLeft:
                Line(P(3f, 6.5f), P(-3.5f, 0f), P(3f, -6.5f));
                break;
            case Kind.ChevronDown:
                Line(P(-6.5f, 3f), P(0f, -3.5f), P(6.5f, 3f));
                break;
            case Kind.ArrowUp:
                Line(P(0f, -7.5f), P(0f, 7.5f));
                Line(P(-6f, 1.5f), P(0f, 7.5f), P(6f, 1.5f));
                break;
            case Kind.ArrowDown:
                Line(P(0f, 7.5f), P(0f, -7.5f));
                Line(P(-6f, -1.5f), P(0f, -7.5f), P(6f, -1.5f));
                break;
            case Kind.Close:
                Line(P(-5.5f, -5.5f), P(5.5f, 5.5f));
                Line(P(-5.5f, 5.5f), P(5.5f, -5.5f));
                break;
            case Kind.Plus:
                Line(P(0f, -7f), P(0f, 7f));
                Line(P(-7f, 0f), P(7f, 0f));
                break;
            case Kind.Trash:
                Line(P(-7.5f, 5.5f), P(7.5f, 5.5f));
                Line(P(-2.5f, 5.5f), P(-2.5f, 8f), P(2.5f, 8f), P(2.5f, 5.5f));
                Line(P(-5.5f, 5.5f), P(-4.5f, -8f), P(4.5f, -8f), P(5.5f, 5.5f));
                Line(P(-1.6f, 2f), P(-1.6f, -4.5f));
                Line(P(1.6f, 2f), P(1.6f, -4.5f));
                break;
            case Kind.Copy:
                LookMesh.Ring(mesh, surface, Rect.FromMinMax(P(-3f, -8f), P(8f, 3f)), 2f * scale, w, ink, clip);
                Line(P(-8f, -3f), P(-8f, 6f), P(1f, 6f));
                break;
            case Kind.Cube:
                Line(P(0f, 9f), P(8f, 4.5f), P(8f, -4.5f), P(0f, -9f), P(-8f, -4.5f), P(-8f, 4.5f), P(0f, 9f));
                Line(P(-8f, 4.5f), P(0f, 0f), P(8f, 4.5f));
                Line(P(0f, 0f), P(0f, -9f));
                break;
            case Kind.Lens:
                LookMesh.Ring(mesh, surface, Rect.FromMinMax(P(-8f, -5f), P(4f, 7f)), 6f * scale, w, ink, clip);
                Line(P(2.5f, -3.5f), P(7.5f, -8.5f));
                break;
        }
    }

    public override bool HitsPoint(in float2 point) => RectTransform?.ArrangedRect.Contains(point) ?? false;
}
