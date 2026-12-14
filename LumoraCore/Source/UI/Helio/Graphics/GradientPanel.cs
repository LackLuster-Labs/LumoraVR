// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Math;

namespace Helio.UI;

[ComponentCategory("UI/Helio/Graphics")]
public sealed class GradientPanel : Graphic
{
    public readonly AssetRef<MaterialAsset> Material;
    public readonly Sync<color> TopLeft;
    public readonly Sync<color> TopRight;
    public readonly Sync<color> BottomRight;
    public readonly Sync<color> BottomLeft;

    private IAssetProvider<MaterialAsset>? _material;
    private color _tl;
    private color _tr;
    private color _br;
    private color _bl;

    public GradientPanel()
    {
        Material = new AssetRef<MaterialAsset>(this);
        TopLeft = new Sync<color>(this, color.White);
        TopRight = new Sync<color>(this, color.White);
        BottomRight = new Sync<color>(this, color.White);
        BottomLeft = new Sync<color>(this, color.White);
    }

    public override bool NeedsMeshPrep => false;

    // trims its quads to RenderData.GeometryClipRect, so it can carry a clip window that rides the chunk
    public override bool TrimsGeometryToClip => true;

    // one quad, the rect itself -xlinka
    public override Rect? MeasureBounds() => RectTransform?.ArrangedRect;

    protected override void MarkRectDirty(RectTransform rect)
    {
        rect.MarkGraphicDirty();
    }

    public override void SnapshotState()
    {
        _material = Material.Target;
        _tl = TopLeft.Value;
        _tr = TopRight.Value;
        _br = BottomRight.Value;
        _bl = BottomLeft.Value;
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

        // null texture = default white sample, so the per-vertex corner colours show directly
        var submesh = renderData.GetSubmesh(_material, null, DrawBatch.RenderData.ImageTexture);
        RawImage.GenerateGradient(submesh.Mesh, submesh, rect, in _tl, in _tr, in _br, in _bl, clipRect);
    }

    public override bool HitsPoint(in float2 point)
    {
        return RectTransform?.ArrangedRect.Contains(point) ?? false;
    }
}
