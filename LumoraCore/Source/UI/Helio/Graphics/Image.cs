// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Math;
using Lumora.Core.Phos;
using SizingKind = Helio.UI.BorderSizing;

namespace Helio.UI;

[ComponentCategory("UI/Helio/Graphics")]
public sealed class Image : Graphic
{
    public readonly SyncRef<Sprite> Sprite;
    public readonly AssetRef<TextureAsset> Texture;
    public readonly AssetRef<MaterialAsset> Material;
    public readonly Sync<Rect> UVRect;
    public readonly Sync<float4> Borders;
    public readonly Sync<color> Tint;
    public readonly Sync<bool> NineSlice;
    public readonly Sync<bool> PreserveAspect;
    public readonly Sync<bool> FlipHorizontal;
    public readonly Sync<bool> FlipVertical;
    // untextured backgrounds use RoundedPanel's geometry and keep their tint bindings -xlinka
    public readonly Sync<float> CornerRadius;
    public readonly Sync<SizingKind> BorderSizing;
    // off = never hit-tested, presses pass through to what's under it
    [OldName("InteractionTarget")]
    public readonly Sync<bool> HitTarget;
    // how much shows, 0 to 1, cut across from the left, up from the bottom, or round clockwise from the top. Reversed
    // starts from the other side, or goes the other way round
    public readonly Sync<ImageFill> FillMethod;
    public readonly Sync<float> Fill;
    public readonly Sync<bool> FillReversed;
    // where the picture goes inside the rect, as a share of it. squashed in whole, never cut, so a bar driven by this
    // keeps its ends
    public readonly Sync<Rect> DrawRect;

    private IAssetProvider<TextureAsset>? _texture;
    private IAssetProvider<MaterialAsset>? _material;
    private Rect _uvRect;
    private float4 _borders;
    private color _tint;
    private bool _nineSlice;
    private bool _preserveAspect;
    private bool _flipH;
    private bool _flipV;
    private float _cornerRadius;
    private bool _fractional;
    private float _borderScale = 1f;
    private float _fixedBorder;
    private float2 _texels;
    private SizingKind _sizing;
    private ImageFill _fillMethod;
    private float _fill = 1f;
    private bool _fillReversed;
    private Rect _drawRect = Rect.UnitRect;

    public Image()
    {
        Sprite = new SyncRef<Sprite>(this);
        Texture = new AssetRef<TextureAsset>(this);
        Material = new AssetRef<MaterialAsset>(this);
        UVRect = new Sync<Rect>(this, Rect.UnitRect);
        Borders = new Sync<float4>(this, float4.Zero);
        Tint = new Sync<color>(this, color.White);
        NineSlice = new Sync<bool>(this, false);
        PreserveAspect = new Sync<bool>(this, false);
        FlipHorizontal = new Sync<bool>(this, false);
        FlipVertical = new Sync<bool>(this, false);
        CornerRadius = new Sync<float>(this, 0f);
        BorderSizing = new Sync<SizingKind>(this, SizingKind.Texels);
        HitTarget = new Sync<bool>(this, true);
        FillMethod = new Sync<ImageFill>(this, ImageFill.Whole);
        Fill = new Sync<float>(this, 1f);
        FillReversed = new Sync<bool>(this, false);
        DrawRect = new Sync<Rect>(this, Rect.UnitRect);
    }

    public override bool NeedsMeshPrep => false;

    // quads trimmed to RenderData.GeometryClipRect so the clip window can ride the chunk
    public override bool TrimsGeometryToClip => true;

    // every quad stays inside the rect, nine-slice cuts it up, preserve-aspect shrinks it, the clip trim only removes area -xlinka
    // a draw rect reaching past the rect grows the bounds with it
    public override Rect? MeasureBounds()
    {
        if (RectTransform is not { } rectTransform)
            return null;
        var rect = rectTransform.ArrangedRect;
        var area = DrawRect.Value;
        return IsWhole(area) ? rect : rect.Encapsulate(Within(rect, area));
    }

    private static bool IsWhole(in Rect area) => area.x == 0f && area.y == 0f && area.width == 1f && area.height == 1f;

    // area is a share of rect, x and y from its min corner
    internal static Rect Within(in Rect rect, in Rect area)
        => new(rect.x + rect.width * area.x, rect.y + rect.height * area.y, rect.width * area.width, rect.height * area.height);

    protected override void MarkRectDirty(RectTransform rect)
    {
        rect.MarkGraphicDirty();
    }

    public override void SnapshotState()
    {
        var sprite = Sprite.Target;
        _texture = Texture.Target ?? sprite?.Texture.Target;
        _material = Material.Target;
        _uvRect = sprite != null ? sprite.UVRect.Value : UVRect.Value;
        _borders = sprite != null ? sprite.Borders.Value : Borders.Value;
        _tint = Tint.Value;
        _nineSlice = NineSlice.Value && HasBorder(_borders);
        _preserveAspect = PreserveAspect.Value;
        _flipH = FlipHorizontal.Value;
        _flipV = FlipVertical.Value;
        _cornerRadius = CornerRadius.Value;
        _fractional = sprite != null && sprite.FractionalBorders.Value;
        _borderScale = sprite != null ? sprite.BorderScale.Value : 1f;
        _fixedBorder = sprite != null ? sprite.FixedBorderSize.Value : 0f;
        _texels = sprite != null ? sprite.TexelSize.Value : float2.Zero;
        _sizing = BorderSizing.Value;
        _fillMethod = FillMethod.Value;
        _fill = float.IsFinite(Fill.Value) ? System.Math.Clamp(Fill.Value, 0f, 1f) : 1f;
        _fillReversed = FillReversed.Value;
        var area = DrawRect.Value;
        _drawRect = float.IsFinite(area.x) && float.IsFinite(area.y) && float.IsFinite(area.width) && float.IsFinite(area.height)
            ? area : Rect.UnitRect;
    }

    public override void EmitGeometry(DrawBatch.RenderData renderData)
    {
        var rectTransform = RectTransform;
        if (rectTransform == null)
        {
            return;
        }

        var rect = rectTransform.ArrangedRect;
        if (!IsWhole(_drawRect))
            rect = Within(rect, _drawRect);
        // GeometryClipRect, not ClipRect, so scroll content bakes full quads
        // the material still carries the real clip rect for the shader, the geometry isn't trimmed to the viewport -xlinka
        var clipRect = renderData.GeometryClipRect;

        if (rect.IsEmpty)
        {
            return;
        }

        if (clipRect.HasValue && !rect.Overlaps(clipRect.Value))
        {
            return;
        }

        // keyed by texture identity, the shared image block is made at submit on main
        var submesh = renderData.GetSubmesh(_material, _texture, DrawBatch.RenderData.ImageTexture);

        if (_texture == null && _cornerRadius > 0f)
        {
            RoundedPanel.EmitRoundedRect(submesh.Mesh, submesh, rect, _cornerRadius, _tint, clipRect);
            return;
        }

        if (_fillMethod != ImageFill.Whole && _fill < 1f)
        {
            WriteFilled(submesh, rect, clipRect);
            return;
        }

        if (_nineSlice)
        {
            if (_fractional || _sizing != SizingKind.Texels || _borderScale != 1f || _texels.x > 0f || _texels.y > 0f)
                WriteSizedNineSlice(submesh, rect, clipRect);
            else
                WriteNineSlice(submesh, rect, clipRect);
            return;
        }

        RawImage.GenerateImage(submesh.Mesh, submesh, rect, _uvRect, _texture?.Asset, _preserveAspect, in _tint, clipRect, _flipH, _flipV);
    }

    public override bool HitsPoint(in float2 point)
    {
        return HitTarget.Value && (RectTransform?.ArrangedRect.Contains(point) ?? false);
    }

    private void WriteNineSlice(PhosTriangleSubmesh submesh, in Rect rect, Rect? clipRect)
    {
        var mesh = submesh.Mesh;

        var borders = ClampBorders(rect, _borders);
        var uvBorders = GetUVBorders(borders, _texture?.Asset);

        float[] xs =
        {
            rect.xMin,
            rect.xMin + borders.x,
            rect.xMax - borders.z,
            rect.xMax
        };

        float[] ys =
        {
            rect.yMin,
            rect.yMin + borders.y,
            rect.yMax - borders.w,
            rect.yMax
        };

        float[] us =
        {
            _uvRect.xMin,
            _uvRect.xMin + uvBorders.x,
            _uvRect.xMax - uvBorders.z,
            _uvRect.xMax
        };

        // atlas V is Y-down and ys is Y-up cause of course they are, walk V in reverse so ys[i] and vs[i] are the
        // same physical row -xlinka
        float[] vs =
        {
            _uvRect.yMax,
            _uvRect.yMax - uvBorders.w,
            _uvRect.yMin + uvBorders.y,
            _uvRect.yMin
        };

        for (int y = 0; y < 3; y++)
        {
            for (int x = 0; x < 3; x++)
            {
                var cellRect = Rect.FromMinMax(
                    new float2(xs[x], ys[y]),
                    new float2(xs[x + 1], ys[y + 1]));

                if (cellRect.IsEmpty)
                {
                    continue;
                }

                var cellUv = Rect.FromMinMax(
                    new float2(us[x], vs[y + 1]),
                    new float2(us[x + 1], vs[y]));

                RawImage.GenerateImage(mesh, submesh, cellRect, cellUv, _texture?.Asset, false, in _tint, clipRect);
            }
        }
    }

    // V runs down the atlas so the frames bottom row is the largest V -xlinka
    private void WriteSizedNineSlice(PhosTriangleSubmesh submesh, in Rect rect, Rect? clipRect)
    {
        var texture = _texture?.Asset;
        float texelsX = _texels.x > 0f ? _texels.x : texture != null && texture.Width > 0 ? texture.Width * _uvRect.width : 0f;
        float texelsY = _texels.y > 0f ? _texels.y : texture != null && texture.Height > 0 ? texture.Height * _uvRect.height : 0f;
        float4 share = _fractional ? _borders
            : texelsX > 0f && texelsY > 0f
                ? new float4(_borders.x / texelsX, _borders.y / texelsY, _borders.z / texelsX, _borders.w / texelsY)
                : float4.Zero;
        float4 drawn = _sizing switch
        {
            SizingKind.CanvasUnits => share * _fixedBorder,
            SizingKind.RectWidths => share * rect.width,
            SizingKind.RectHeights => share * rect.height,
            _ => new float4(share.x * texelsX, share.y * texelsY, share.z * texelsX, share.w * texelsY),
        } * (float.IsFinite(_borderScale) ? MathF.Max(_borderScale, 0f) : 1f);

        float across = drawn.x + drawn.z;
        if (across > rect.width && across > 0f)
        {
            float fit = rect.width / across;
            drawn = new float4(drawn.x * fit, drawn.y, drawn.z * fit, drawn.w);
        }
        float up = drawn.y + drawn.w;
        if (up > rect.height && up > 0f)
        {
            float fit = rect.height / up;
            drawn = new float4(drawn.x, drawn.y * fit, drawn.z, drawn.w * fit);
        }

        Span<float> xs = stackalloc float[] { rect.xMin, rect.xMin + drawn.x, rect.xMax - drawn.z, rect.xMax };
        Span<float> ys = stackalloc float[] { rect.yMin, rect.yMin + drawn.y, rect.yMax - drawn.w, rect.yMax };
        Span<float> us = stackalloc float[]
        {
            _uvRect.xMin, _uvRect.xMin + share.x * _uvRect.width, _uvRect.xMax - share.z * _uvRect.width, _uvRect.xMax,
        };
        Span<float> vs = stackalloc float[]
        {
            _uvRect.yMax, _uvRect.yMax - share.y * _uvRect.height, _uvRect.yMin + share.w * _uvRect.height, _uvRect.yMin,
        };

        for (int y = 0; y < 3; y++)
        {
            for (int x = 0; x < 3; x++)
            {
                var cellRect = Rect.FromMinMax(new float2(xs[x], ys[y]), new float2(xs[x + 1], ys[y + 1]));
                if (cellRect.IsEmpty)
                    continue;
                var cellUv = Rect.FromMinMax(new float2(us[x], vs[y + 1]), new float2(us[x + 1], vs[y]));
                RawImage.GenerateImage(submesh.Mesh, submesh, cellRect, cellUv, texture, false, in _tint, clipRect);
            }
        }
    }

    // part of the picture: a strip of it, or a fan round its middle with a point on the rim at each corner it passes.
    // a fan that a clip window would cut is drawn as far as it goes, the clip is the shader's then
    private void WriteFilled(PhosTriangleSubmesh submesh, Rect rect, Rect? clipRect)
    {
        if (_fill <= 0f)
            return;
        var mesh = submesh.Mesh;
        if (_fillMethod is ImageFill.Across or ImageFill.Up)
        {
            bool across = _fillMethod == ImageFill.Across;
            float size = across ? rect.width : rect.height;
            float shown = size * _fill;
            float uvSize = (across ? _uvRect.width : _uvRect.height) * _fill;
            Rect part, uv;
            if (across)
            {
                part = _fillReversed ? Rect.FromMinMax(new float2(rect.xMax - shown, rect.yMin), new float2(rect.xMax, rect.yMax))
                    : Rect.FromMinMax(new float2(rect.xMin, rect.yMin), new float2(rect.xMin + shown, rect.yMax));
                uv = _fillReversed ? Rect.FromMinMax(new float2(_uvRect.xMax - uvSize, _uvRect.yMin), new float2(_uvRect.xMax, _uvRect.yMax))
                    : Rect.FromMinMax(new float2(_uvRect.xMin, _uvRect.yMin), new float2(_uvRect.xMin + uvSize, _uvRect.yMax));
            }
            else
            {
                // V runs down the picture, the bottom of the rect is the largest V
                part = _fillReversed ? Rect.FromMinMax(new float2(rect.xMin, rect.yMax - shown), new float2(rect.xMax, rect.yMax))
                    : Rect.FromMinMax(new float2(rect.xMin, rect.yMin), new float2(rect.xMax, rect.yMin + shown));
                uv = _fillReversed ? Rect.FromMinMax(new float2(_uvRect.xMin, _uvRect.yMin), new float2(_uvRect.xMax, _uvRect.yMin + uvSize))
                    : Rect.FromMinMax(new float2(_uvRect.xMin, _uvRect.yMax - uvSize), new float2(_uvRect.xMax, _uvRect.yMax));
            }
            RawImage.GenerateImage(mesh, submesh, part, uv, _texture?.Asset, false, in _tint, clipRect, _flipH, _flipV);
            return;
        }
        var centre = new float2((rect.xMin + rect.xMax) * 0.5f, (rect.yMin + rect.yMax) * 0.5f);
        float turn = MathF.PI * 2f * _fill;
        float sign = _fillReversed ? 1f : -1f;
        int Vertex(float2 at)
        {
            int index = mesh.VertexCount;
            mesh.IncreaseVertexCount(1);
            mesh.RawPositions[index] = new float3(at.x, at.y, 0f);
            mesh.RawNormals[index] = float3.Backward;
            mesh.RawTangents[index] = new float4(float3.Right, -1f);
            mesh.RawColors[index] = _tint;
            float u = rect.width > 0f ? (at.x - rect.xMin) / rect.width : 0.5f;
            float v = rect.height > 0f ? (at.y - rect.yMin) / rect.height : 0.5f;
            mesh.SetUV(0, index, new float2(_uvRect.xMin + u * _uvRect.width, _uvRect.yMax - v * _uvRect.height));
            return index;
        }
        // the rim point at an angle from straight up, on the rect's edge
        float2 Rim(float angle)
        {
            float x = MathF.Sin(angle * -sign), y = MathF.Cos(angle);
            float halfW = rect.width * 0.5f, halfH = rect.height * 0.5f;
            float scale = MathF.Min(MathF.Abs(x) > 1e-6f ? halfW / MathF.Abs(x) : float.MaxValue, MathF.Abs(y) > 1e-6f ? halfH / MathF.Abs(y) : float.MaxValue);
            return new float2(centre.x + x * scale, centre.y + y * scale);
        }
        var angles = new System.Collections.Generic.List<float> { 0f };
        float corner = MathF.Atan2(rect.width, rect.height);
        foreach (var at in new[] { corner, MathF.PI - corner, MathF.PI + corner, MathF.PI * 2f - corner })
        {
            if (at < turn)
                angles.Add(at);
        }
        angles.Add(turn);
        int middle = Vertex(centre);
        int previous = Vertex(Rim(angles[0]));
        for (int i = 1; i < angles.Count; i++)
        {
            int next = Vertex(Rim(angles[i]));
            if (_fillReversed)
                submesh.AddTriangle(middle, next, previous);
            else
                submesh.AddTriangle(middle, previous, next);
            previous = next;
        }
    }

    private static bool HasBorder(in float4 borders)
    {
        return borders.x > 0f || borders.y > 0f || borders.z > 0f || borders.w > 0f;
    }

    private static float4 ClampBorders(in Rect rect, in float4 borders)
    {
        float halfWidth = rect.width * 0.5f;
        float halfHeight = rect.height * 0.5f;
        return new float4(
            Clamp(borders.x, 0f, halfWidth),
            Clamp(borders.y, 0f, halfHeight),
            Clamp(borders.z, 0f, halfWidth),
            Clamp(borders.w, 0f, halfHeight)
        );
    }

    private static float4 GetUVBorders(in float4 borders, TextureAsset? texture)
    {
        if (texture == null || texture.Width <= 0 || texture.Height <= 0)
        {
            return float4.Zero;
        }

        return new float4(
            borders.x / texture.Width,
            borders.y / texture.Height,
            borders.z / texture.Width,
            borders.w / texture.Height
        );
    }

    private static float Clamp(float value, float min, float max)
    {
        if (value < min) return min;
        if (value > max) return max;
        return value;
    }
}
