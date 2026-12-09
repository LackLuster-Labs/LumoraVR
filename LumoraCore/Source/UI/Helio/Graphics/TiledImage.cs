// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Math;
using Lumora.Core.Phos;

namespace Helio.UI;

[ComponentCategory("UI/Helio/Graphics")]
public sealed class TiledImage : Graphic
{
    public enum TileMeasure
    {
        [OldName("Absolute")]
        CanvasUnits,
        [OldName("RectWidth")]
        RectWidths,
        [OldName("RectHeight")]
        RectHeights
    }

    public readonly AssetRef<TextureAsset> Texture;
    public readonly AssetRef<MaterialAsset> Material;
    public readonly Sync<color> Tint;
    [OldName("SizeBasis")]
    public readonly Sync<TileMeasure> MeasureTilesIn;
    public readonly Sync<float2> TileSize;
    [OldName("TileOffset")]
    public readonly Sync<float2> PatternOffset;
    [OldName("InteractionTarget")]
    public readonly Sync<bool> HitTarget;

    private IAssetProvider<TextureAsset>? _textureProvider;
    private IAssetProvider<MaterialAsset>? _material;
    private TextureAsset? _texture;
    private color _tint;
    private TileMeasure _measureTilesIn;
    private float2 _tileSize;
    private float2 _patternOffset;
    private bool _hitTarget;

    public TiledImage()
    {
        Texture = new AssetRef<TextureAsset>(this);
        Material = new AssetRef<MaterialAsset>(this);
        Tint = new Sync<color>(this, color.White);
        MeasureTilesIn = new Sync<TileMeasure>(this, TileMeasure.CanvasUnits);
        TileSize = new Sync<float2>(this, new float2(32f, 32f));
        PatternOffset = new Sync<float2>(this, float2.Zero);
        HitTarget = new Sync<bool>(this, true);
    }

    public override bool NeedsMeshPrep => false;

    // quads trimmed to RenderData.GeometryClipRect so the clip window can ride the chunk
    public override bool TrimsGeometryToClip => true;

    // tiles are clamped to the rect on every edge, the rect is the bound -xlinka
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
        _measureTilesIn = MeasureTilesIn.Value;
        _tileSize = TileSize.Value;
        _patternOffset = PatternOffset.Value;
        _hitTarget = HitTarget.Value;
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

        var tileSize = ResolveTileSize(rect);
        if (tileSize.x <= 0f || tileSize.y <= 0f)
        {
            return;
        }

        // keyed by texture identity, the shared image block is made at submit on main
        var submesh = renderData.GetSubmesh(_material, _textureProvider, DrawBatch.RenderData.ImageTexture);
        GenerateTiles(submesh.Mesh, submesh, rect, tileSize, _patternOffset, _texture, in _tint, clipRect);
    }

    public override bool HitsPoint(in float2 point)
    {
        return _hitTarget && (RectTransform?.ArrangedRect.Contains(point) ?? false);
    }

    private static void GenerateTiles(
        PhosMesh mesh,
        PhosTriangleSubmesh submesh,
        in Rect rect,
        in float2 tileSize,
        in float2 tileOffset,
        TextureAsset? texture,
        in color tint,
        Rect? clipRect)
    {
        float startX = rect.xMin + PositiveModulo(tileOffset.x, tileSize.x);
        float startY = rect.yMin + PositiveModulo(tileOffset.y, tileSize.y);

        while (startX > rect.xMin)
        {
            startX -= tileSize.x;
        }

        while (startY > rect.yMin)
        {
            startY -= tileSize.y;
        }

        for (float y = startY; y < rect.yMax; y += tileSize.y)
        {
            float tileYMin = MathF.Max(y, rect.yMin);
            float tileYMax = MathF.Min(y + tileSize.y, rect.yMax);
            if (tileYMax <= tileYMin)
            {
                continue;
            }

            for (float x = startX; x < rect.xMax; x += tileSize.x)
            {
                float tileXMin = MathF.Max(x, rect.xMin);
                float tileXMax = MathF.Min(x + tileSize.x, rect.xMax);
                if (tileXMax <= tileXMin)
                {
                    continue;
                }

                var tileRect = Rect.FromMinMax(new float2(tileXMin, tileYMin), new float2(tileXMax, tileYMax));
                var uvRect = new Rect(
                    (tileXMin - x) / tileSize.x,
                    (y + tileSize.y - tileYMax) / tileSize.y,
                    (tileXMax - tileXMin) / tileSize.x,
                    (tileYMax - tileYMin) / tileSize.y
                );
                RawImage.GenerateImage(mesh, submesh, tileRect, uvRect, texture, false, in tint, clipRect);
            }
        }
    }

    private float2 ResolveTileSize(in Rect rect)
    {
        return _measureTilesIn switch
        {
            TileMeasure.RectWidths => _tileSize * rect.width,
            TileMeasure.RectHeights => _tileSize * rect.height,
            _ => _tileSize
        };
    }

    private static float PositiveModulo(float value, float modulus)
    {
        float result = value % modulus;
        return result < 0f ? result + modulus : result;
    }
}
