// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Helio.UI;

// a shade that fades from one edge to the other. strength is 0 to 1 as the eye sees it, two corner colours blended in
// linear light come out far too thin in the middle so it goes in steps - xlinka
[ComponentCategory("UI/Helio/Graphics")]
public sealed class ShadePanel : Graphic
{
    public readonly Sync<color> Color;
    public readonly Sync<float> Top;
    public readonly Sync<float> Bottom;
    // canvas units, only the stronger end is rounded
    public readonly Sync<float> CornerRadius;

    private const int Steps = 10;
    private const int CornerSteps = 6;

    private color _color;
    private float _top;
    private float _bottom;
    private float _radius;

    public ShadePanel()
    {
        Color = new Sync<color>(this, color.Black);
        Top = new Sync<float>(this, 0f);
        Bottom = new Sync<float>(this, 0f);
        CornerRadius = new Sync<float>(this, 0f);
    }

    public override bool NeedsMeshPrep => false;

    public override Rect? MeasureBounds() => RectTransform?.ArrangedRect;

    protected override void MarkRectDirty(RectTransform rect) => rect.MarkGraphicDirty();

    public override void SnapshotState()
    {
        _color = Color.Value;
        _top = Clamp01(Top.Value);
        _bottom = Clamp01(Bottom.Value);
        _radius = CornerRadius.Value;
    }

    public override void EmitGeometry(DrawBatch.RenderData renderData)
    {
        if (RectTransform?.ArrangedRect is not { IsEmpty: false } rect || _color.a <= 0f || _top <= 0f && _bottom <= 0f)
            return;

        var mesh = renderData.Mesh;
        mesh.HasColors = true;
        mesh.SetHasUV(0, true);
        var submesh = renderData.GetSubmesh(null);

        bool up = _top > _bottom;
        float radius = System.Math.Clamp(_radius, 0f, MathF.Min(rect.width * 0.5f, rect.height));
        int rows = Steps + (radius > 0f ? CornerSteps : 0) + 1;
        int first = mesh.VertexCount;
        mesh.IncreaseVertexCount(rows * 2);
        for (int i = 0; i < rows; i++)
        {
            // distance from the stronger edge
            float far = i <= CornerSteps && radius > 0f
                ? radius * (1f - MathF.Cos(i / (float)CornerSteps * MathF.PI * 0.5f))
                : radius + (rect.height - radius) * ((i - (rows - 1 - Steps)) / (float)Steps);
            float inset = far < radius ? radius - MathF.Sqrt(MathF.Max(0f, radius * radius - (radius - far) * (radius - far))) : 0f;
            float y = up ? rect.yMax - far : rect.yMin + far;
            float strength = up ? _top + (_bottom - _top) * (far / rect.height) : _bottom + (_top - _bottom) * (far / rect.height);
            var tint = _color.WithAlpha(_color.a * (1f - MathF.Pow(1f - strength, 2.2f)));
            int at = first + i * 2;
            mesh.RawPositions[at] = new float3(rect.xMin + inset, y, 0f);
            mesh.RawPositions[at + 1] = new float3(rect.xMax - inset, y, 0f);
            mesh.RawColors[at] = tint;
            mesh.RawColors[at + 1] = tint;
            mesh.SetUV(0, at, float2.Zero);
            mesh.SetUV(0, at + 1, float2.Zero);
            if (i == 0)
                continue;
            int low = up ? at : at - 2;
            int high = up ? at - 2 : at;
            submesh.AddTriangle(low, low + 1, high + 1);
            submesh.AddTriangle(low, high + 1, high);
        }
    }

    public override bool HitsPoint(in float2 point) => RectTransform?.ArrangedRect.Contains(point) ?? false;

    private static float Clamp01(float value) => float.IsFinite(value) ? System.Math.Clamp(value, 0f, 1f) : 0f;
}
