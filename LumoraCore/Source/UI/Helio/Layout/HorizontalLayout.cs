// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core;
using Lumora.Core.Math;

namespace Helio.UI.Layout;

[ComponentCategory("UI/Helio/Layout")]
public class HorizontalLayout : LayoutController
{
    public readonly Sync<float> Spacing;
    public readonly Sync<float> PaddingLeft;
    public readonly Sync<float> PaddingRight;
    public readonly Sync<float> PaddingTop;
    public readonly Sync<float> PaddingBottom;
    public readonly Sync<bool> ForceExpandWidth;
    public readonly Sync<bool> ForceExpandHeight;
    public readonly Sync<bool> CenterChildren;
    // vertical cross axis placement when not force-expanded, default Center
    public readonly Sync<LayoutAlignment> CrossAlignment;
    // horizontal main axis distribution when not force-expanded, like justify-content
    public readonly Sync<MainAxisAlignment> MainAlignment;

    private float _spacing;
    private float _padLeft;
    private float _padRight;
    private float _padTop;
    private float _padBottom;
    private bool _forceExpandWidth;
    private bool _forceExpandHeight;
    private bool _centerChildren;
    private LayoutAlignment _crossAlignment;
    private MainAxisAlignment _mainAlignment;
    private readonly List<LayoutMetrics> _metrics = new();
    private readonly List<LayoutSizing.Element> _elements = new();
    private readonly List<RectTransform> _arranged = new();

    public HorizontalLayout()
    {
        Spacing = new Sync<float>(this, 0f);
        PaddingLeft = new Sync<float>(this, 0f);
        PaddingRight = new Sync<float>(this, 0f);
        PaddingTop = new Sync<float>(this, 0f);
        PaddingBottom = new Sync<float>(this, 0f);
        ForceExpandWidth = new Sync<bool>(this, true);
        ForceExpandHeight = new Sync<bool>(this, true);
        CenterChildren = new Sync<bool>(this, false);
        CrossAlignment = new Sync<LayoutAlignment>(this, LayoutAlignment.Center);
        MainAlignment = new Sync<MainAxisAlignment>(this, MainAxisAlignment.Start);
    }

    protected override void FlagChanges(RectTransform rect)
    {
        // also sizes children on the vertical cross axis via PaddingTop/Bottom, ForceExpandHeight and CrossAlignment,
        // so invalidate both axes -xlinka
        rect.MarkInvalidateHorizontalLayout();
        rect.MarkInvalidateVerticalLayout();
    }

    public override void PrepareCompute()
    {
        _spacing = Spacing.Value;
        _padLeft = PaddingLeft.Value;
        _padRight = PaddingRight.Value;
        _padTop = PaddingTop.Value;
        _padBottom = PaddingBottom.Value;
        _forceExpandWidth = ForceExpandWidth.Value;
        _forceExpandHeight = ForceExpandHeight.Value;
        _centerChildren = CenterChildren.Value;
        _crossAlignment = CrossAlignment.Value;
        _mainAlignment = MainAlignment.Value;
    }

    public override void ArrangeChildren(IReadOnlyList<RectTransform> all)
    {
        if (RectTransform == null) return;
        // an IgnoreLayout child takes no place or spacing, the canvas anchors it to this rect
        var children = LayoutSizing.Arranged(all, _arranged);
        if (children.Count == 0) return;

        // arrange in the placed rect, a RectLerp on this slot moves the rect and whats anchored to it, not what this
        // layout arranges
        var rect = RectTransform.PlacedComputeRect;
        float innerWidth = rect.width - _padLeft - _padRight;
        if (innerWidth < 0f) innerWidth = 0f;

        float yMin = rect.yMin + _padBottom;
        float yMax = rect.yMax - _padTop;
        float availableHeight = yMax - yMin;
        if (availableHeight < 0f) availableHeight = 0f;

        _metrics.Clear();
        for (int i = 0; i < children.Count; i++)
        {
            if (LayoutSizing.IsIgnored(children[i]))
            {
                _metrics.Add(default);
                continue;
            }
            var m = LayoutSizing.Measured(children[i], LayoutDirection.Horizontal);
            var margin = LayoutSizing.GetMargin(children[i]);
            float mainMargin = margin.x + margin.z; // left + right
            m.Min += mainMargin;
            m.Preferred += mainMargin;
            _metrics.Add(m);
        }

        LayoutSizing.Distribute(innerWidth, _spacing, _padLeft, _metrics, _elements, _forceExpandWidth);

        if (!_forceExpandWidth)
        {
            // CenterChildren = back-compat shortcut, maps Start to Center
            var mainAlign = _mainAlignment;
            if (_centerChildren && mainAlign == MainAxisAlignment.Start)
                mainAlign = MainAxisAlignment.Center;
            LayoutSizing.AlignMainAxis(_elements, innerWidth, _padLeft, _spacing, mainAlign);
        }

        for (int i = 0; i < children.Count; i++)
        {
            if (LayoutSizing.IsIgnored(children[i])) continue;
            var element = _elements[i];
            var margin = LayoutSizing.GetMargin(children[i]);
            float mainMargin = margin.x + margin.z;  // left + right
            float crossMargin = margin.y + margin.w; // bottom + top

            float childX = rect.xMin + element.Offset + margin.x;
            float childWidth = element.Size - mainMargin;
            if (childWidth < 0f) childWidth = 0f;

            float cellHeight = availableHeight - crossMargin;
            if (cellHeight < 0f) cellHeight = 0f;
            float childHeight = cellHeight;
            float childY = yMin + margin.y;

            if (!_forceExpandHeight)
            {
                var vertical = LayoutSizing.Measured(children[i], LayoutDirection.Vertical);
                childHeight = vertical.Flexible > 0f ? cellHeight : Max(vertical.Min, Min(vertical.Preferred, cellHeight));
                // per-metric rules let a child's min overflow the row, otherwise it's clamped to the row
                if (RectTransform.Canvas is not { PerMetricPriority.Value: true })
                    childHeight = Clamp(childHeight, 0f, cellHeight);
                // cross axis is vertical, y-up, Start=top End=bottom Center=middle
                float align = _crossAlignment switch { LayoutAlignment.Start => 1f, LayoutAlignment.End => 0f, _ => 0.5f };
                childY = yMin + margin.y + (cellHeight - childHeight) * align;
            }

            children[i].SetLocalComputeRect(new Rect(childX, childY, childWidth, childHeight));
        }
    }

    private readonly List<RectTransform> _measureChildren = new();

    public override void EnsureValidMetrics(LayoutDirection direction)
    {
        if (RectTransform == null) return;

        float min = 0f;
        float preferred = 0f;
        float flexible = 0f;
        LayoutSizing.CollectMeasureChildren(RectTransform, _measureChildren);
        int count = 0;

        for (int i = 0; i < _measureChildren.Count; i++)
        {
            if (LayoutSizing.IsIgnored(_measureChildren[i])) continue;
            count++;
            var metrics = LayoutSizing.Measured(_measureChildren[i], direction);
            var margin = LayoutSizing.GetMargin(_measureChildren[i]);
            if (direction == LayoutDirection.Horizontal)
            {
                float mm = margin.x + margin.z;
                min += metrics.Min + mm;
                preferred += metrics.Preferred + mm;
                flexible += metrics.Flexible;
            }
            else
            {
                float cm = margin.y + margin.w;
                min = Max(min, metrics.Min + cm);
                preferred = Max(preferred, metrics.Preferred + cm);
                flexible += metrics.Flexible;
            }
        }

        float padding = direction == LayoutDirection.Horizontal ? _padLeft + _padRight : _padTop + _padBottom;
        float spacing = direction == LayoutDirection.Horizontal ? _spacing * Max(0, count - 1) : 0f;

        if (direction == LayoutDirection.Horizontal)
        {
            _minWidth = min + padding + spacing;
            _preferredWidth = preferred + padding + spacing;
            _flexibleWidth = flexible;
        }
        else
        {
            _minHeight = min + padding;
            _preferredHeight = preferred + padding;
            // cross-axis flexible is the sum of the childrens not flexible/count. dividing erodes a nested flexible
            // childs pull to ~0 and collapses the poor thing under a ForceExpand=false parent -xlinka
            _flexibleHeight = LayoutSizing.CrossFlexible(RectTransform, flexible, count);
        }
    }

    private static float Min(float a, float b) => a < b ? a : b;
    private static float Max(float a, float b) => a > b ? a : b;
    private static int Max(int a, int b) => a > b ? a : b;
    private static float Clamp(float value, float min, float max)
    {
        if (value < min) return min;
        if (value > max) return max;
        return value;
    }
}
