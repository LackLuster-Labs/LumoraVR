// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Math;

namespace Helio.UI.Layout;

[ComponentCategory("UI/Helio/Layout")]
public sealed class LayoutElement : CanvasParticipant, ILayoutElement
{
    // x=left, y=bottom, z=right, w=top
    public readonly Sync<float4> Margin;

    public readonly Sync<float> MinWidth;
    public readonly Sync<float> PreferredWidth;
    public readonly Sync<float> FlexibleWidth;
    public readonly Sync<float> MinHeight;
    public readonly Sync<float> PreferredHeight;
    public readonly Sync<float> FlexibleHeight;
    [OldName("PriorityValue")]
    public readonly Sync<int> Precedence;
    [OldName("UseZeroMetrics")]
    public readonly Sync<bool> AllowZero;

    private float? _minWidth;
    private float? _preferredWidth;
    private float? _flexibleWidth;
    private float? _minHeight;
    private float? _preferredHeight;
    private float? _flexibleHeight;
    private int _priority;

    public LayoutElement()
    {
        Margin = new Sync<float4>(this, float4.Zero);
        MinWidth = new Sync<float>(this, -1f);
        PreferredWidth = new Sync<float>(this, -1f);
        FlexibleWidth = new Sync<float>(this, -1f);
        MinHeight = new Sync<float>(this, -1f);
        PreferredHeight = new Sync<float>(this, -1f);
        FlexibleHeight = new Sync<float>(this, -1f);
        Precedence = new Sync<int>(this, 1);
        AllowZero = new Sync<bool>(this, false);
    }

    float? ILayoutElement.MinWidth => _minWidth;
    float? ILayoutElement.PreferredWidth => _preferredWidth;
    float? ILayoutElement.FlexibleWidth => _flexibleWidth;
    float? ILayoutElement.MinHeight => _minHeight;
    float? ILayoutElement.PreferredHeight => _preferredHeight;
    float? ILayoutElement.FlexibleHeight => _flexibleHeight;
    int ILayoutElement.Precedence => _priority;

    public SizeMetric SizeChanges { get; private set; }

    public override void OnAwake()
    {
        base.OnAwake();
        // per-axis handlers, routing through MarkRectDirty which is a no-op below collapses every change to both axes
        // and nothing gets skipped -xlinka
        MinWidth.OnChanged += _ => RectTransform?.DirtyHorizontal();
        PreferredWidth.OnChanged += _ => RectTransform?.DirtyHorizontal();
        FlexibleWidth.OnChanged += _ => RectTransform?.DirtyHorizontal();
        MinHeight.OnChanged += _ => RectTransform?.DirtyVertical();
        PreferredHeight.OnChanged += _ => RectTransform?.DirtyVertical();
        FlexibleHeight.OnChanged += _ => RectTransform?.DirtyVertical();
        Precedence.OnChanged += _ => RectTransform?.MarkChangeDirty();
        AllowZero.OnChanged += _ => RectTransform?.MarkChangeDirty();
        // margin moves and sizes the element on both axes, invalidate both
        Margin.OnChanged += _ => RectTransform?.MarkChangeDirty();
    }

    public override void SnapshotState()
    {
        TakeSize(ref _minWidth, MinWidth.Value, SizeMetric.MinWidth);
        TakeSize(ref _preferredWidth, PreferredWidth.Value, SizeMetric.PreferredWidth);
        TakeSize(ref _flexibleWidth, FlexibleWidth.Value, SizeMetric.FlexibleWidth);
        TakeSize(ref _minHeight, MinHeight.Value, SizeMetric.MinHeight);
        TakeSize(ref _preferredHeight, PreferredHeight.Value, SizeMetric.PreferredHeight);
        TakeSize(ref _flexibleHeight, FlexibleHeight.Value, SizeMetric.FlexibleHeight);
        _priority = Precedence.Value;
    }

    public void ResetSizeChanges()
    {
        SizeChanges = SizeMetric.None;
    }

    public void MeasureSizes(LayoutDirection direction) { }

    public SizeMetric MaskSizeChanges(SizeMetric metrics)
    {
        return metrics & ~OverriddenMetrics;
    }

    public void OnWidthArranged() { }
    public void OnHeightArranged() { }

    protected override void MarkRectDirty(RectTransform rect)
    {
        // no-op on purpose, per-Sync OnChanged handlers route per axis and a catch-all here collapses every change to both -xlinka
    }

    private SizeMetric OverriddenMetrics
    {
        get
        {
            SizeMetric metrics = SizeMetric.None;
            if (_minWidth.HasValue) metrics |= SizeMetric.MinWidth;
            if (_preferredWidth.HasValue) metrics |= SizeMetric.PreferredWidth;
            if (_flexibleWidth.HasValue) metrics |= SizeMetric.FlexibleWidth;
            if (_minHeight.HasValue) metrics |= SizeMetric.MinHeight;
            if (_preferredHeight.HasValue) metrics |= SizeMetric.PreferredHeight;
            if (_flexibleHeight.HasValue) metrics |= SizeMetric.FlexibleHeight;
            return metrics;
        }
    }

    private void TakeSize(ref float? field, float value, SizeMetric metric)
    {
        float? next;
        if (AllowZero.Value)
        {
            next = value < 0f ? null : value;
        }
        else
        {
            next = value <= 0f ? null : value;
        }

        if (field != next)
        {
            field = next;
            SizeChanges |= metric;
        }
    }
}
