// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

// a member row's grip, a slim pill with a soft glow in the middle of its rect. the whole rect takes the press so the
// hit area stays as wide as the old chip
[ComponentCategory("Utility/Inspectors")]
public sealed class GripPill : Graphic
{
    public readonly Sync<color> Tint;
    // canvas units
    public readonly Sync<float> Width;
    public readonly Sync<float> Height;
    // 0..1, share of the tint the glow starts at
    public readonly Sync<float> Glow;

    private color _tint;
    private float _width;
    private float _height;
    private float _glow;

    private const float Spread = 4f;

    public GripPill()
    {
        Tint = new Sync<color>(this, color.White);
        Width = new Sync<float>(this, 6f);
        Height = new Sync<float>(this, 26f);
        Glow = new Sync<float>(this, 0.2f);
    }

    public override bool NeedsMeshPrep => false;
    public override bool TrimsGeometryToClip => true;
    public override Rect? MeasureBounds() => RectTransform?.ArrangedRect;

    protected override void MarkRectDirty(RectTransform rect) => rect.MarkGraphicDirty();

    public override void SnapshotState()
    {
        _tint = Tint.Value;
        _width = Width.Value;
        _height = Height.Value;
        _glow = System.Math.Clamp(Glow.Value, 0f, 1f);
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
        // the glow stays inside the rect, no ink lands outside the bounds the batcher was told about
        float width = MathF.Min(_width, MathF.Max(0f, rect.width - Spread * 2f));
        float height = MathF.Min(_height, MathF.Max(0f, rect.height - Spread * 2f));
        if (width <= 0f || height <= 0f)
            return;
        var centre = rect.Center;
        var pill = Rect.FromMinMax(centre - new float2(width, height) * 0.5f, centre + new float2(width, height) * 0.5f);
        var submesh = LookMesh.Surface(renderData);
        LookMesh.Halo(renderData.Mesh, submesh, pill, width * 0.5f, Spread, _tint.WithAlpha(_tint.a * _glow), clip);
        LookMesh.Fill(renderData.Mesh, submesh, pill, width * 0.5f, _tint, clip);
    }

    public override bool HitsPoint(in float2 point) => RectTransform?.ArrangedRect.Contains(point) ?? false;
}
