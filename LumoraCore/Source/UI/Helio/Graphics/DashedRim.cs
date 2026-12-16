// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Helio.UI;

// the edge of a rounded rect in dashes, drawn on the inside of it. the dashes stretch a little so a whole number of them
// goes round and no short one is left at the seam - xlinka
[ComponentCategory("Hidden")]
public sealed class DashedRim : Graphic
{
    public readonly Sync<color> Tint;
    public readonly Sync<float> CornerRadius;
    public readonly Sync<float> Thickness;
    public readonly Sync<float> Dash;
    public readonly Sync<float> Gap;

    // canvas units between two points on a dash, short enough for a corner
    private const float Step = 2f;

    private color _tint;
    private float _radius;
    private float _thickness;
    private float _dash;
    private float _gap;

    public DashedRim()
    {
        Tint = new Sync<color>(this, color.White);
        CornerRadius = new Sync<float>(this, 12f);
        Thickness = new Sync<float>(this, 1f);
        Dash = new Sync<float>(this, 4f);
        Gap = new Sync<float>(this, 3f);
    }

    public override bool NeedsMeshPrep => false;

    public override bool TrimsGeometryToClip => true;

    public override Rect? MeasureBounds() => RectTransform?.ArrangedRect;

    public override bool HitsPoint(in float2 point) => false;

    protected override void MarkRectDirty(RectTransform rect) => rect.MarkGraphicDirty();

    public override void SnapshotState()
    {
        _tint = Tint.Value;
        _radius = CornerRadius.Value;
        _thickness = Thickness.Value;
        _dash = Dash.Value;
        _gap = Gap.Value;
    }

    public override void EmitGeometry(DrawBatch.RenderData renderData)
    {
        var rectTransform = RectTransform;
        if (rectTransform == null || _tint.a <= 0f || _thickness <= 0f || _dash <= 0f)
            return;
        var rect = rectTransform.ArrangedRect;
        if (rect.IsEmpty)
            return;
        var clip = renderData.GeometryClipRect;
        if (clip.HasValue && !rect.Overlaps(clip.Value))
            return;
        bool whole = !clip.HasValue || clip.Value.xMin <= rect.xMin && clip.Value.xMax >= rect.xMax
            && clip.Value.yMin <= rect.yMin && clip.Value.yMax >= rect.yMax;

        float half = _thickness * 0.5f;
        var path = new Path(Rect.FromMinMax(new float2(rect.xMin + half, rect.yMin + half), new float2(rect.xMax - half, rect.yMax - half)),
            _radius - half);
        int count = System.Math.Max(1, (int)MathF.Round(path.Length / (_dash + MathF.Max(_gap, 0f))));
        float pitch = path.Length / count;
        float drawn = pitch * _dash / (_dash + MathF.Max(_gap, 0f));

        var mesh = renderData.Mesh;
        mesh.HasColors = true;
        mesh.SetHasUV(0, true);
        var submesh = renderData.GetSubmesh((IAssetProvider<MaterialAsset>?)null);
        int steps = System.Math.Max(1, (int)MathF.Ceiling(drawn / Step));
        for (int i = 0; i < count; i++)
        {
            float from = i * pitch;
            if (!whole)
            {
                for (int s = 0; s < steps; s++)
                {
                    path.At(from + drawn * s / steps, out var a, out var an);
                    path.At(from + drawn * (s + 1) / steps, out var b, out var bn);
                    RoundedPanel.EmitPolygon(mesh, submesh, new List<float2>(4) { a + an * half, b + bn * half, b - bn * half, a - an * half }, _tint, clip);
                }
                continue;
            }
            int first = mesh.VertexCount;
            mesh.IncreaseVertexCount((steps + 1) * 2);
            for (int s = 0; s <= steps; s++)
            {
                path.At(from + drawn * s / steps, out var point, out var normal);
                Set(mesh, first + s * 2, point + normal * half);
                Set(mesh, first + s * 2 + 1, point - normal * half);
            }
            // the path runs counter clockwise with the normal out, so outer, next outer, next inner faces the canvas way
            for (int s = 0; s < steps; s++)
            {
                int at = first + s * 2;
                submesh.AddTriangle(at, at + 2, at + 3);
                submesh.AddTriangle(at, at + 3, at + 1);
            }
        }
    }

    private void Set(Lumora.Core.Phos.PhosMesh mesh, int index, in float2 point)
    {
        mesh.RawPositions[index] = new float3(point.x, point.y, 0f);
        mesh.RawColors[index] = _tint;
        mesh.SetUV(0, index, float2.Zero);
    }

    // counter clockwise from the left end of the bottom edge
    private readonly struct Path
    {
        private readonly Rect _rect;
        private readonly float _radius;
        private readonly float _across;
        private readonly float _up;
        private readonly float _arc;
        public readonly float Length;

        public Path(in Rect rect, float radius)
        {
            _rect = rect;
            _radius = System.Math.Clamp(radius, 0f, MathF.Max(0f, MathF.Min(rect.width, rect.height) * 0.5f));
            _across = MathF.Max(0f, rect.width - _radius * 2f);
            _up = MathF.Max(0f, rect.height - _radius * 2f);
            _arc = MathF.PI * 0.5f * _radius;
            Length = 2f * (_across + _up) + 4f * _arc;
        }

        public void At(float along, out float2 point, out float2 normal)
        {
            if (along >= Length)
                along -= Length;
            for (int side = 0; side < 4; side++)
            {
                bool level = (side & 1) == 0;
                float straight = level ? _across : _up;
                if (along <= straight)
                {
                    point = side switch
                    {
                        0 => new float2(_rect.xMin + _radius + along, _rect.yMin),
                        1 => new float2(_rect.xMax, _rect.yMin + _radius + along),
                        2 => new float2(_rect.xMax - _radius - along, _rect.yMax),
                        _ => new float2(_rect.xMin, _rect.yMax - _radius - along),
                    };
                    normal = side switch
                    {
                        0 => new float2(0f, -1f),
                        1 => new float2(1f, 0f),
                        2 => new float2(0f, 1f),
                        _ => new float2(-1f, 0f),
                    };
                    return;
                }
                along -= straight;
                if (along <= _arc || side == 3)
                {
                    float angle = (side - 1) * MathF.PI * 0.5f + (_radius > 0f ? along / _radius : 0f);
                    normal = new float2(MathF.Cos(angle), MathF.Sin(angle));
                    var middle = new float2(side is 0 or 1 ? _rect.xMax - _radius : _rect.xMin + _radius,
                        side is 0 or 3 ? _rect.yMin + _radius : _rect.yMax - _radius);
                    point = middle + normal * _radius;
                    return;
                }
                along -= _arc;
            }
            point = new float2(_rect.xMin, _rect.yMin);
            normal = new float2(0f, -1f);
        }
    }
}
