// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Helio.UI;

[ComponentCategory("UI/Helio/Graphics")]
public sealed class RawImage : Graphic
{
    public readonly AssetRef<TextureAsset> Texture;
    public readonly AssetRef<MaterialAsset> Material;
    public readonly Sync<color> Tint;
    public readonly Sync<Rect> UVRect;
    public readonly Sync<bool> PreserveAspect;
    public readonly Sync<bool> Cover;
    public readonly Sync<bool> FlipHorizontal;
    public readonly Sync<bool> FlipVertical;
    // off = never hit-tested, presses pass through to what's under it
    [OldName("InteractionTarget")]
    public readonly Sync<bool> HitTarget;
    public readonly Sync<bool> Animate;
    // canvas units, half the size makes a circle. the last unit fades out so the edge is smooth without a stencil
    public readonly Sync<float> CornerRadius;

    private const float Fade = 1f;

    private IAssetProvider<TextureAsset>? _textureProvider;
    private IAssetProvider<MaterialAsset>? _material;
    private TextureAsset? _texture;
    private color _tint;
    private Rect _uvRect;
    private bool _preserveAspect;
    private bool _cover;
    private bool _flipH;
    private bool _flipV;
    private bool _animate;
    private float _cornerRadius;

    public RawImage()
    {
        Texture = new AssetRef<TextureAsset>(this);
        Material = new AssetRef<MaterialAsset>(this);
        Tint = new Sync<color>(this, color.White);
        UVRect = new Sync<Rect>(this, Rect.UnitRect);
        PreserveAspect = new Sync<bool>(this, false);
        Cover = new Sync<bool>(this, false);
        FlipHorizontal = new Sync<bool>(this, false);
        FlipVertical = new Sync<bool>(this, false);
        HitTarget = new Sync<bool>(this, true);
        Animate = new Sync<bool>(this, false);
        CornerRadius = new Sync<float>(this, 0f);
    }

    public override bool NeedsMeshPrep => false;

    // quads trimmed to RenderData.GeometryClipRect so the clip window can ride the chunk
    public override bool TrimsGeometryToClip => true;

    // one quad, the rect itself. preserve-aspect insets it, the clip trim only removes area -xlinka
    public override Rect? MeasureBounds() => RectTransform?.ArrangedRect;

    protected override void MarkRectDirty(RectTransform rect)
    {
        rect.MarkGraphicDirty();
    }

    public override void SnapshotState()
    {
        _textureProvider = Texture.Target;
        _material = Material.Target;
        _texture = Texture.Asset;
        _tint = Tint.Value;
        _uvRect = UVRect.Value;
        _preserveAspect = PreserveAspect.Value;
        _cover = Cover.Value;
        _flipH = FlipHorizontal.Value;
        _flipV = FlipVertical.Value;
        _animate = Animate.Value;
        _cornerRadius = CornerRadius.Value;
    }

    public override void EmitGeometry(DrawBatch.RenderData renderData)
    {
        var rectTransform = RectTransform;
        if (rectTransform == null)
        {
            return;
        }

        var rect = rectTransform.ArrangedRect;
        if (rect.IsEmpty)
        {
            return;
        }

        var clipRect = renderData.GeometryClipRect;
        if (clipRect.HasValue && !rect.Overlaps(clipRect.Value))
        {
            return;
        }

        // keyed by texture identity, the shared image block is made at submit on main
        // a frame sheet bakes its first frame, the material slides the window along the sheet when it plays
        var texture = _texture;
        bool sheet = texture != null && texture.AnimationFrames > 1;
        var submesh = renderData.GetSubmesh(_material, _textureProvider,
            sheet && !_animate ? DrawBatch.RenderData.ImageTextureStill : DrawBatch.RenderData.ImageTexture);
        var frameUv = sheet ? FirstFrame(_uvRect, texture!) : _uvRect;
        if (sheet && _animate)
            renderData.NotePlaying(texture!.AnimationFps);
        var uv = _cover ? CoverWindow(rect, frameUv, texture) : frameUv;
        if (_cornerRadius > 0f)
        {
            var shown = FitRect(rect, uv, _texture, _preserveAspect && !_cover);
            // mipmaps of a frame sheet blend each frame into its neighbour, so stay a little inside the edge
            if (sheet)
                uv = new Rect(uv.x + uv.width * 0.02f, uv.y + uv.height * 0.02f, uv.width * 0.96f, uv.height * 0.96f);
            EmitRounded(submesh.Mesh, submesh, shown, uv, _cornerRadius, in _tint, clipRect, _flipH, _flipV);
            return;
        }
        GenerateImage(submesh.Mesh, submesh, rect, uv, _texture, _preserveAspect && !_cover, in _tint, clipRect, _flipH, _flipV);
    }

    private static Rect FirstFrame(in Rect uvRect, TextureAsset texture)
    {
        var cell = texture.AnimationFrameRect(0);
        return new Rect(cell.x + uvRect.x * cell.width, cell.y + uvRect.y * cell.height, uvRect.width * cell.width, uvRect.height * cell.height);
    }

    private static Rect CoverWindow(in Rect rect, in Rect uvRect, TextureAsset? texture)
    {
        if (texture == null || texture.Width <= 0 || texture.Height <= 0 || rect.width <= 0f || rect.height <= 0f
            || uvRect.width <= 0f || uvRect.height <= 0f)
            return uvRect;
        float source = texture.Width * uvRect.width / (texture.Height * uvRect.height);
        float target = rect.width / rect.height;
        if (source > target)
        {
            float width = uvRect.width * target / source;
            return new Rect(uvRect.x + (uvRect.width - width) * 0.5f, uvRect.y, width, uvRect.height);
        }
        float height = uvRect.height * source / target;
        return new Rect(uvRect.x, uvRect.y + (uvRect.height - height) * 0.5f, uvRect.width, height);
    }

    // two rings of rim points round a solid middle, the outer ring see-through
    private static void EmitRounded(PhosMesh mesh, PhosTriangleSubmesh submesh, in Rect rect, in Rect uvRect, float radius, in color tint,
        Rect? clipRect, bool flipHorizontal, bool flipVertical)
    {
        float half = MathF.Min(rect.width, rect.height) * 0.5f;
        radius = System.Math.Clamp(radius, 0f, half);
        float fade = MathF.Min(Fade, half);
        // a chord strays from the arc by r(1 - cos(a/2)), a twentieth of a unit is out of sight
        float step = 2f * MathF.Acos(1f - MathF.Min(0.05f / MathF.Max(radius, 0.05f), 1f));
        int perCorner = System.Math.Clamp((int)MathF.Ceiling(MathF.PI * 0.5f / MathF.Max(step, 0.01f)), 4, 48);
        var outer = RoundedPanel.RoundedPerimeter(rect, radius, perCorner);
        var inset = Rect.FromMinMax(new float2(rect.xMin + fade, rect.yMin + fade), new float2(rect.xMax - fade, rect.yMax - fade));
        var inner = RoundedPanel.RoundedPerimeter(inset, MathF.Max(0f, radius - fade), perCorner);

        PrepareMesh(mesh);
        float uLeft = flipHorizontal ? uvRect.xMax : uvRect.xMin;
        float uRight = flipHorizontal ? uvRect.xMin : uvRect.xMax;
        float vTop = flipVertical ? uvRect.yMax : uvRect.yMin;
        float vBottom = flipVertical ? uvRect.yMin : uvRect.yMax;
        var area = rect;
        var ink = tint;
        int Vertex(in float3 at)
        {
            int index = mesh.VertexCount;
            mesh.IncreaseVertexCount(1);
            mesh.RawPositions[index] = new float3(at.x, at.y, 0f);
            mesh.RawNormals[index] = float3.Backward;
            mesh.RawTangents[index] = new float4(float3.Right, -1f);
            mesh.RawColors[index] = new color(ink.r, ink.g, ink.b, ink.a * at.z);
            float u = area.width > 0f ? (at.x - area.xMin) / area.width : 0.5f;
            float v = area.height > 0f ? (area.yMax - at.y) / area.height : 0.5f;
            mesh.SetUV(0, index, new float2(Lerp(uLeft, uRight, u), Lerp(vTop, vBottom, v)));
            return index;
        }

        int count = inner.Count;
        bool cut = clipRect is { } window && !(window.xMin <= rect.xMin && window.yMin <= rect.yMin && window.xMax >= rect.xMax && window.yMax >= rect.yMax);
        if (!cut)
        {
            var centre = new float3((rect.xMin + rect.xMax) * 0.5f, (rect.yMin + rect.yMax) * 0.5f, 1f);
            int middle = Vertex(centre);
            int rim = mesh.VertexCount;
            for (int i = 0; i < count; i++)
            {
                Vertex(new float3(inner[i].x, inner[i].y, 1f));
                Vertex(new float3(outer[i].x, outer[i].y, 0f));
            }
            for (int i = 0; i < count; i++)
            {
                int a = rim + i * 2;
                int b = rim + (i + 1) % count * 2;
                submesh.AddTriangle(middle, a, b);
                submesh.AddTriangle(a, a + 1, b + 1);
                submesh.AddTriangle(a, b + 1, b);
            }
            return;
        }

        // partly outside the clip rect, so every piece gets cut to it. z carries the opacity
        void Piece(List<float3> points)
        {
            points = CutEdge(points, 0, clipRect!.Value.xMin, true);
            points = CutEdge(points, 0, clipRect.Value.xMax, false);
            points = CutEdge(points, 1, clipRect.Value.yMin, true);
            points = CutEdge(points, 1, clipRect.Value.yMax, false);
            if (points.Count < 3)
                return;
            int first = Vertex(points[0]);
            int previous = Vertex(points[1]);
            for (int i = 2; i < points.Count; i++)
            {
                int next = Vertex(points[i]);
                submesh.AddTriangle(first, previous, next);
                previous = next;
            }
        }
        var body = new List<float3>(count);
        foreach (var point in inner)
            body.Add(new float3(point.x, point.y, 1f));
        Piece(body);
        for (int i = 0; i < count; i++)
        {
            int next = (i + 1) % count;
            Piece(new List<float3>(4)
            {
                new(inner[i].x, inner[i].y, 1f), new(outer[i].x, outer[i].y, 0f), new(outer[next].x, outer[next].y, 0f), new(inner[next].x, inner[next].y, 1f),
            });
        }
    }

    private static List<float3> CutEdge(List<float3> input, int axis, float edge, bool keepGreater)
    {
        var output = new List<float3>(input.Count + 2);
        if (input.Count == 0)
            return output;
        var previous = input[input.Count - 1];
        float before = (axis == 0 ? previous.x : previous.y) - edge;
        foreach (var current in input)
        {
            float distance = (axis == 0 ? current.x : current.y) - edge;
            bool inside = keepGreater ? distance >= 0f : distance <= 0f;
            bool wasInside = keepGreater ? before >= 0f : before <= 0f;
            if (inside != wasInside)
                output.Add(previous + (current - previous) * (before / (before - distance)));
            if (inside)
                output.Add(current);
            previous = current;
            before = distance;
        }
        return output;
    }

    public override bool HitsPoint(in float2 point)
    {
        return HitTarget.Value && (RectTransform?.ArrangedRect.Contains(point) ?? false);
    }

    public static int GenerateImage(
        PhosMesh mesh,
        PhosTriangleSubmesh submesh,
        Rect rect,
        Rect uvRect,
        TextureAsset? texture,
        bool preserveAspect,
        in color tint,
        Rect? clipRect = null,
        bool flipHorizontal = false,
        bool flipVertical = false)
    {
        PrepareMesh(mesh);
        rect = FitRect(rect, uvRect, texture, preserveAspect);

        // uv bounds per screen edge. a flip swaps which source edge lands on which screen edge, so clipping stays
        // right when flipped
        float uLeft = flipHorizontal ? uvRect.xMax : uvRect.xMin;
        float uRight = flipHorizontal ? uvRect.xMin : uvRect.xMax;
        float vTop = flipVertical ? uvRect.yMax : uvRect.yMin;
        float vBottom = flipVertical ? uvRect.yMin : uvRect.yMax;

        if (clipRect.HasValue && !ClipImage(ref rect, ref uLeft, ref uRight, ref vTop, ref vBottom, clipRect.Value))
        {
            return -1;
        }

        int first = mesh.VertexCount;
        mesh.IncreaseVertexCount(4);

        mesh.RawPositions[first] = new float3(rect.xMin, rect.yMax, 0f);
        mesh.RawPositions[first + 1] = new float3(rect.xMax, rect.yMax, 0f);
        mesh.RawPositions[first + 2] = new float3(rect.xMax, rect.yMin, 0f);
        mesh.RawPositions[first + 3] = new float3(rect.xMin, rect.yMin, 0f);

        for (int i = 0; i < 4; i++)
        {
            mesh.RawNormals[first + i] = float3.Backward;
            mesh.RawTangents[first + i] = new float4(float3.Right, -1f);
            mesh.RawColors[first + i] = tint;
        }

        mesh.SetUV(0, first, new float2(uLeft, vTop));
        mesh.SetUV(0, first + 1, new float2(uRight, vTop));
        mesh.SetUV(0, first + 2, new float2(uRight, vBottom));
        mesh.SetUV(0, first + 3, new float2(uLeft, vBottom));

        submesh.AddQuadAsTriangles(first, first + 1, first + 2, first + 3);
        return first;
    }

    public static int GenerateGradient(
        PhosMesh mesh,
        PhosTriangleSubmesh submesh,
        Rect rect,
        in color topLeft,
        in color topRight,
        in color bottomRight,
        in color bottomLeft,
        Rect? clipRect = null)
    {
        PrepareMesh(mesh);

        var draw = rect;
        if (clipRect.HasValue)
        {
            draw = rect.Intersection(clipRect.Value);
            if (draw.IsEmpty)
            {
                return -1;
            }
        }

        color cTL = SampleGradient(rect, draw.xMin, draw.yMax, topLeft, topRight, bottomRight, bottomLeft);
        color cTR = SampleGradient(rect, draw.xMax, draw.yMax, topLeft, topRight, bottomRight, bottomLeft);
        color cBR = SampleGradient(rect, draw.xMax, draw.yMin, topLeft, topRight, bottomRight, bottomLeft);
        color cBL = SampleGradient(rect, draw.xMin, draw.yMin, topLeft, topRight, bottomRight, bottomLeft);

        int first = mesh.VertexCount;
        mesh.IncreaseVertexCount(4);

        mesh.RawPositions[first] = new float3(draw.xMin, draw.yMax, 0f);
        mesh.RawPositions[first + 1] = new float3(draw.xMax, draw.yMax, 0f);
        mesh.RawPositions[first + 2] = new float3(draw.xMax, draw.yMin, 0f);
        mesh.RawPositions[first + 3] = new float3(draw.xMin, draw.yMin, 0f);

        for (int i = 0; i < 4; i++)
        {
            mesh.RawNormals[first + i] = float3.Backward;
            mesh.RawTangents[first + i] = new float4(float3.Right, -1f);
        }

        mesh.RawColors[first] = cTL;
        mesh.RawColors[first + 1] = cTR;
        mesh.RawColors[first + 2] = cBR;
        mesh.RawColors[first + 3] = cBL;

        mesh.SetUV(0, first, new float2(0f, 0f));
        mesh.SetUV(0, first + 1, new float2(1f, 0f));
        mesh.SetUV(0, first + 2, new float2(1f, 1f));
        mesh.SetUV(0, first + 3, new float2(0f, 1f));

        submesh.AddQuadAsTriangles(first, first + 1, first + 2, first + 3);
        return first;
    }

    // bilinear over the four corner colors. v = 0 at the bottom yMin, 1 at the top yMax
    private static color SampleGradient(in Rect rect, float x, float y,
        in color topLeft, in color topRight, in color bottomRight, in color bottomLeft)
    {
        float u = rect.width > 0f ? (x - rect.xMin) / rect.width : 0f;
        float v = rect.height > 0f ? (y - rect.yMin) / rect.height : 0f;
        var top = LerpColor(topLeft, topRight, u);
        var bottom = LerpColor(bottomLeft, bottomRight, u);
        return LerpColor(bottom, top, v);
    }

    private static color LerpColor(in color a, in color b, float t)
        => new color(a.r + (b.r - a.r) * t, a.g + (b.g - a.g) * t, a.b + (b.b - a.b) * t, a.a + (b.a - a.a) * t);

    private static Rect FitRect(Rect rect, in Rect uvRect, TextureAsset? texture, bool preserveAspect)
    {
        if (!preserveAspect || texture == null || texture.Width <= 0 || texture.Height <= 0 || uvRect.IsEmpty || rect.IsEmpty)
        {
            return rect;
        }

        float imageWidth = texture.Width * uvRect.width;
        float imageHeight = texture.Height * uvRect.height;
        if (imageWidth <= 0f || imageHeight <= 0f)
        {
            return rect;
        }

        float imageAspect = imageWidth / imageHeight;
        float rectAspect = rect.width / rect.height;

        if (rectAspect > imageAspect)
        {
            float width = rect.height * imageAspect;
            rect.x += (rect.width - width) * 0.5f;
            rect.width = width;
        }
        else
        {
            float height = rect.width / imageAspect;
            rect.y += (rect.height - height) * 0.5f;
            rect.height = height;
        }

        return rect;
    }

    // lerps the directional uv bounds to the clipped region. flipped images work since uLeft/uRight and vTop/vBottom
    // already encode the source->screen direction
    private static bool ClipImage(ref Rect rect, ref float uLeft, ref float uRight, ref float vTop, ref float vBottom, in Rect clipRect)
    {
        var clipped = rect.Intersection(clipRect);
        if (clipped.IsEmpty)
        {
            return false;
        }

        if (clipped == rect)
        {
            return true;
        }

        float left = (clipped.xMin - rect.xMin) / rect.width;
        float right = (clipped.xMax - rect.xMin) / rect.width;
        float top = (rect.yMax - clipped.yMax) / rect.height;
        float bottom = (rect.yMax - clipped.yMin) / rect.height;

        float nL = Lerp(uLeft, uRight, left);
        float nR = Lerp(uLeft, uRight, right);
        float nT = Lerp(vTop, vBottom, top);
        float nB = Lerp(vTop, vBottom, bottom);
        uLeft = nL;
        uRight = nR;
        vTop = nT;
        vBottom = nB;
        rect = clipped;
        return true;
    }

    private static float Lerp(float from, float to, float t)
    {
        return from + (to - from) * t;
    }

    private static void PrepareMesh(PhosMesh mesh)
    {
        mesh.HasNormals = true;
        mesh.HasTangents = true;
        mesh.HasColors = true;
        mesh.SetHasUV(0, true);
    }
}
