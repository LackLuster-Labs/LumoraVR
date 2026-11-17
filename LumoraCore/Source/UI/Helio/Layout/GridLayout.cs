// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core;
using Lumora.Core.Math;

namespace Helio.UI.Layout;

[ComponentCategory("UI/Helio/Layout")]
public class GridLayout : LayoutController
{
    public readonly Sync<int> Columns;
    public readonly Sync<float> Spacing;
    public readonly Sync<float> PaddingLeft;
    public readonly Sync<float> PaddingRight;
    public readonly Sync<float> PaddingTop;
    public readonly Sync<float> PaddingBottom;

    // canvas units. x > 0 = fixed-cell mode, y <= 0 = square
    public readonly Sync<float2> CellSize;

    private int _columns;
    private float _spacing;
    private float _padLeft;
    private float _padRight;
    private float _padTop;
    private float _padBottom;
    private float2 _cellSize;

    public GridLayout()
    {
        Columns = new Sync<int>(this, 3);
        Spacing = new Sync<float>(this, 0f);
        PaddingLeft = new Sync<float>(this, 0f);
        PaddingRight = new Sync<float>(this, 0f);
        PaddingTop = new Sync<float>(this, 0f);
        PaddingBottom = new Sync<float>(this, 0f);
        CellSize = new Sync<float2>(this, float2.Zero);
    }

    protected override void FlagChanges(RectTransform rect)
    {
        rect.MarkChangeDirty();
    }

    public override void PrepareCompute()
    {
        _columns = Math.Max(1, Columns.Value);
        _spacing = Spacing.Value;
        _padLeft = PaddingLeft.Value;
        _padRight = PaddingRight.Value;
        _padTop = PaddingTop.Value;
        _padBottom = PaddingBottom.Value;
        _cellSize = CellSize.Value;
    }

    private readonly List<RectTransform> _arranged = new();

    public override void ArrangeChildren(IReadOnlyList<RectTransform> all)
    {
        if (RectTransform == null) return;
        var children = LayoutSizing.Arranged(all, _arranged);
        if (children.Count == 0) return;

        var rect = RectTransform.LocalComputeRect;
        float xStart = rect.xMin + _padLeft;
        float yTop = rect.yMax - _padTop;

        if (_cellSize.x > 0f)
        {
            float cellW = _cellSize.x;
            float cellH = _cellSize.y > 0f ? _cellSize.y : cellW;
            float available = rect.width - _padLeft - _padRight;
            int cols = Math.Max(1, (int)((available + _spacing) / (cellW + _spacing)));

            for (int i = 0; i < children.Count; i++)
            {
                int col = i % cols;
                int row = i / cols;
                float x = xStart + col * (cellW + _spacing);
                float yBottom = yTop - row * (cellH + _spacing) - cellH;
                children[i].SetLocalComputeRect(new Rect(x, yBottom, cellW, cellH));
            }
            return;
        }

        // fixed-column mode, cells split the rect evenly
        int columns = _columns;
        int rows = (children.Count + columns - 1) / columns;

        float innerWidth = rect.width - _padLeft - _padRight - _spacing * (columns - 1);
        float innerHeight = rect.height - _padTop - _padBottom - _spacing * (rows - 1);
        if (innerWidth < 0f) innerWidth = 0f;
        if (innerHeight < 0f) innerHeight = 0f;

        float colW = innerWidth / columns;
        float rowH = innerHeight / rows;

        for (int i = 0; i < children.Count; i++)
        {
            int col = i % columns;
            int row = i / columns;
            float x = xStart + col * (colW + _spacing);
            float yBottom = yTop - row * (rowH + _spacing) - rowH;
            children[i].SetLocalComputeRect(new Rect(x, yBottom, colW, rowH));
        }
    }
}
