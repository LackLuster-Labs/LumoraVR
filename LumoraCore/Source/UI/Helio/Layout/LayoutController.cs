// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Helio.UI.Layout;

// TODO full multi-pass metrics solver, subclasses only fill ArrangeChildren and the canvas pump calls it -xlinka
public abstract class LayoutController : CanvasParticipant, ILayoutElement
{
    // positions children into the layout's own ArrangedRect. canvas pump calls it after parent anchor rects are
    // resolved -xlinka
    public virtual void ArrangeChildren(IReadOnlyList<RectTransform> children) { }

    protected float _minWidth;
    protected float _preferredWidth;
    protected float _flexibleWidth;
    protected float _minHeight;
    protected float _preferredHeight;
    protected float _flexibleHeight;

    public float? MinWidth => _minWidth;
    public float? PreferredWidth => _preferredWidth;
    public float? FlexibleWidth => _flexibleWidth;

    public float? MinHeight => _minHeight;
    public float? PreferredHeight => _preferredHeight;
    public float? FlexibleHeight => _flexibleHeight;

    public virtual int Precedence => 0;

    public SizeMetric SizeChanges { get; protected set; }

    public virtual bool AlwaysRemeasureWidth => false;
    public virtual bool AlwaysRemeasureHeight => false;

    public virtual SizeMetric MaskSizeChanges(SizeMetric metrics) => metrics;

    public virtual bool ShouldDrive(RectTransform child) => true;

    public void ResetSizeChanges() => SizeChanges = SizeMetric.None;

    public virtual void MeasureSizes(LayoutDirection direction) { }
    public virtual void OnChildSizesDirty(LayoutDirection direction) { }
    public virtual void OnWidthArranged() { }
    public virtual void OnHeightArranged() { }

    internal virtual void ComputeLayout(LayoutDirection direction, int depth, int pass) { }

    internal virtual void UpdateComponents(List<CanvasParticipant> components)
    {
    }

    protected bool SetMetric<T>(ref T field, T value, SizeMetric? changedMetric,
        bool invalidateHorizontal = false, bool invalidateVertical = false)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;

        field = value;

        if (changedMetric.HasValue)
        {
            SizeChanges |= changedMetric.Value;
        }

        if (invalidateHorizontal)
        {
            RectTransform?.DirtyHorizontal();
        }
        if (invalidateVertical)
        {
            RectTransform?.DirtyVertical();
        }

        return true;
    }
}
