// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Helio.UI;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

// a rounded box of the inspector, a value's dark well, a button's plate or a card. a rim colour draws an outline
// inside the edge, a rule colour a thin line along the bottom, the axis colour under a vector's lanes
[ComponentCategory("Utility/Inspectors")]
public sealed class LookPlate : Graphic
{
    public readonly Sync<color> Tint;
    public readonly Sync<color> Rule;
    public readonly Sync<float> CornerRadius;
    public readonly Sync<color> Rim;
    // canvas units
    public readonly Sync<float> RimWidth;

    private color _tint;
    private color _rule;
    private float _radius;
    private color _rim;
    private float _rimWidth;

    // canvas units
    private const float RuleHeight = 2f;

    public LookPlate()
    {
        Tint = new Sync<color>(this, color.White);
        Rule = new Sync<color>(this, color.Transparent);
        CornerRadius = new Sync<float>(this, 9f);
        Rim = new Sync<color>(this, color.Transparent);
        RimWidth = new Sync<float>(this, 1f);
    }

    public override bool NeedsMeshPrep => false;
    public override bool TrimsGeometryToClip => true;
    public override Rect? MeasureBounds() => RectTransform?.ArrangedRect;

    protected override void MarkRectDirty(RectTransform rect) => rect.MarkGraphicDirty();

    public override void SnapshotState()
    {
        _tint = Tint.Value;
        _rule = Rule.Value;
        _radius = CornerRadius.Value;
        _rim = Rim.Value;
        _rimWidth = RimWidth.Value;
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
        var submesh = LookMesh.Surface(renderData);
        if (_rule.a > 0f && rect.height > RuleHeight * 2f)
        {
            // the rule shows below a box lifted off it, so it bends up the rounded corners like an inset edge
            LookMesh.Fill(renderData.Mesh, submesh, rect, _radius, _rule, clip);
            rect = Rect.FromMinMax(new float2(rect.xMin, rect.yMin + RuleHeight), new float2(rect.xMax, rect.yMax));
        }
        if (_rim.a > 0f && _rimWidth > 0f)
        {
            LookMesh.Ring(renderData.Mesh, submesh, rect, _radius, _rimWidth, _rim, clip);
            rect = Rect.FromMinMax(new float2(rect.xMin + _rimWidth, rect.yMin + _rimWidth), new float2(rect.xMax - _rimWidth, rect.yMax - _rimWidth));
            float inner = _radius - _rimWidth;
            LookMesh.Fill(renderData.Mesh, submesh, rect, inner > 0f ? inner : 0f, _tint, clip);
            return;
        }
        LookMesh.Fill(renderData.Mesh, submesh, rect, _radius, _tint, clip);
    }

    public override bool HitsPoint(in float2 point) => RectTransform?.ArrangedRect.Contains(point) ?? false;
}
