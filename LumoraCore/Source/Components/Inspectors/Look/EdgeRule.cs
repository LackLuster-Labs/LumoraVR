// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

// the faint guide line down the left of an open component's rows
[ComponentCategory("Utility/Inspectors")]
public sealed class EdgeRule : Graphic
{
    public readonly Sync<color> Tint;
    // canvas units from the left edge, and the line's width
    public readonly Sync<float> Inset;
    public readonly Sync<float> Width;

    private color _tint;
    private float _inset;
    private float _width;

    public EdgeRule()
    {
        Tint = new Sync<color>(this, color.White);
        Inset = new Sync<float>(this, 6f);
        Width = new Sync<float>(this, 2f);
    }

    public override bool NeedsMeshPrep => false;
    public override bool TrimsGeometryToClip => true;
    public override Rect? MeasureBounds() => RectTransform?.ArrangedRect;

    protected override void MarkRectDirty(RectTransform rect) => rect.MarkGraphicDirty();

    public override void SnapshotState()
    {
        _tint = Tint.Value;
        _inset = Inset.Value;
        _width = Width.Value;
    }

    public override void EmitGeometry(DrawBatch.RenderData renderData)
    {
        if (RectTransform is not { } rectTransform || _tint.a <= 0f || _width <= 0f)
            return;
        var rect = rectTransform.ArrangedRect;
        if (rect.IsEmpty)
            return;
        var clip = renderData.GeometryClipRect;
        if (clip.HasValue && !rect.Overlaps(clip.Value))
            return;
        var line = Rect.FromMinMax(new float2(rect.xMin + _inset, rect.yMin + 2f), new float2(rect.xMin + _inset + _width, rect.yMax - 2f));
        LookMesh.Fill(renderData.Mesh, LookMesh.Surface(renderData), line, _width * 0.5f, _tint, clip);
    }

    // decoration only, presses go to the rows
    public override bool HitsPoint(in float2 point) => false;
}
