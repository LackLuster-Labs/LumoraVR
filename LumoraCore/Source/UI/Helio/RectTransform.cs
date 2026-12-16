// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI.Layout;
using Lumora.Core;
using Lumora.Core.Math;

namespace Helio.UI;

// Canvas caches rects in ArrangedRect after ComputeRects and ApplyLayout
[SingleInstancePerSlot]
[ComponentCategory("UI/Helio")]
public class RectTransform : Component
{
    [Flags]
    public enum RectDirty
    {
        None = 0,
        Rect = 1 << 0,
        Layout = 1 << 1,
        Components = 1 << 2,
        Structure = 1 << 3,
        ChildOrder = 1 << 4,
    }

    // anchors are in parent 0..1 space, offsets in parent local units -xlinka
    public readonly Sync<float2> AnchorMin;
    public readonly Sync<float2> AnchorMax;
    public readonly Sync<float2> OffsetMin;
    public readonly Sync<float2> OffsetMax;
    public readonly Sync<float2> Pivot;

    private Rect _arrangedRect;
    // rect from anchors or parent layout, before a RectLerp on the slot moves it
    private Rect _placedRect;
    private RectLerp? _blend;
    private Rect _boundingRect;
    private RectDirty _dirtyFlags;
    // _layoutSelfDirty = own layout inputs changed, _descendantLayoutDirty = something below changed and bubbled up
    // both start true so the first pass computes everything. the layout pass skips a clean subtree whose recomputed
    // rect matches the cache -xlinka
    private bool _layoutSelfDirty = true;
    private bool _descendantLayoutDirty = true;
    private RectTransform? _rectParent;
    private readonly List<RectTransform> _rectChildren = new();
    private Canvas? _registeredCanvas;
    // bottom-up min/preferred/flexible per axis, filled by the canvas MEASURE pass before the top-down arrange
    // without it a flexible child inside a plain container collapses to 0 -xlinka
    private AxisSizes _measuredHorizontal;
    private AxisSizes _measuredVertical;
    private bool _metricsValid;
    private bool _metricsDirtyH = true;
    private bool _metricsDirtyV = true;

    public RectTransform()
    {
        AnchorMin = new Sync<float2>(this, new float2(0.5f, 0.5f));
        AnchorMax = new Sync<float2>(this, new float2(0.5f, 0.5f));
        OffsetMin = new Sync<float2>(this, new float2(-50f, -50f));
        OffsetMax = new Sync<float2>(this, new float2(50f, 50f));
        Pivot = new Sync<float2>(this, new float2(0.5f, 0.5f));
    }

    public Rect ArrangedRect => _arrangedRect;
    public Rect PlacedRect => _placedRect;
    internal RectLerp? BlendedBy => _blend;

    internal void SetBlend(RectLerp lerp)
    {
        if (ReferenceEquals(_blend, lerp))
            return;
        _blend = lerp;
        MarkChangeDirty();
    }

    internal void ClearBlend(RectLerp lerp)
    {
        if (ReferenceEquals(_blend, lerp))
            _blend = null;
    }
    public Rect BoundingRect => _boundingRect;
    public Canvas? Canvas => _registeredCanvas;
    public RectTransform? RectParent => _rectParent;
    public IReadOnlyList<RectTransform> RectChildren => _rectChildren;
    public int ChildrenCount => _rectChildren.Count;

    // call after ComputeRects, any earlier and it aggregates the 100x100 pre-layout default -xlinka
    internal void UpdateBounds()
    {
        var bounds = _arrangedRect;
        for (int i = 0; i < _rectChildren.Count; i++)
        {
            var child = _rectChildren[i];
            if (!child.Slot.ActiveSelf.Value) continue;
            child.UpdateBounds();
            bounds = bounds.Encapsulate(child._boundingRect);
        }
        _boundingRect = bounds;
    }

    // anchor/offset/pivot change. scoped, only this rects chunk subtree re-lays-out, like a slider handle moving, not
    // the whole canvas
    public new void MarkChangeDirty()
    {
        _dirtyFlags |= RectDirty.Rect | RectDirty.Layout;
        SignalLayoutDirty(scoped: true);
        // an anchor/offset/pivot move can resize either axis, both metrics go stale
        BubbleMetricsDirty(true, true);
    }

    public void DirtyHorizontal()
    {
        _dirtyFlags |= RectDirty.Layout;
        SignalLayoutDirty(scoped: true);
        BubbleMetricsDirty(true, false);
    }

    public void DirtyVertical()
    {
        _dirtyFlags |= RectDirty.Layout;
        SignalLayoutDirty(scoped: true);
        BubbleMetricsDirty(false, true);
    }

    public void RescanComponents()
    {
        _dirtyFlags |= RectDirty.Components;
        MarkLayoutSelfDirty();
        var canvas = ResolveCanvas();
        if (canvas != null)
            canvas.MarkStructuralDirty(this);
        else
            SignalLayoutDirty(scoped: false);
        BubbleMetricsDirty(true, true);
    }

    public override void OnChanges()
    {
        base.OnChanges();
        MarkChangeDirty();
    }

    public override void OnAwake()
    {
        base.OnAwake();
        // OnAwake not OnStart, OnStart can run after the content is first shown and miss it so its blank till a tab swap, ffs
        if (Slot != null)
        {
            Slot.ActiveChanged += OnSlotActiveChanged;
            Slot.ChildOrderChanged += OnChildOrderChanged;
        }
    }

    public override void OnDestroy()
    {
        if (Slot != null)
        {
            Slot.ActiveChanged -= OnSlotActiveChanged;
            Slot.ChildOrderChanged -= OnChildOrderChanged;
        }

        // mark the PARENT, RescanComponents only fires on the rect whose components moved so a destroyed
        // subtree leaves the surviving parents layout stale and rows below keep old positions -xlinka
        var parent = _rectParent;
        if (parent != null && !parent.IsDestroyed)
            parent.RescanComponents();

        base.OnDestroy();
    }

    private void OnChildOrderChanged(Slot slot) => RescanComponents();

    private void OnSlotActiveChanged(Slot slot)
    {
        _dirtyFlags |= RectDirty.Structure;
        MarkLayoutSelfDirty();
        BubbleMetricsDirty(true, true);
        var canvas = ResolveCanvas();
        if (canvas == null)
            return;

        if (ParticipatesInParentLayout())
        {
            // the parent measures the children of its last pass and one that was just switched on isnt in there, so its siblings get
            // squeezed for room that was never counted. clearing the list makes the parent look again - xlinka
            Slot?.Parent?.GetComponent<RectTransform>()?.ClearRectChildren();
            canvas.MarkVisibilityDirty();
        }
        else
            canvas.MarkVisibilityDirty(this);
    }

    // true when a parent LayoutController arranges this slot, toggling it moves siblings and needs a layout pass
    // free-anchored slots can't reflow anything -xlinka
    private bool ParticipatesInParentLayout()
    {
        var parent = Slot?.Parent;
        if (parent == null)
            return false;
        var layout = parent.GetComponent<LayoutController>();
        return layout != null && layout.Enabled.Value;
    }

    // visual-only change like tint or texture, re-mesh the chunk, no layout. keeps hover/press tints off the layout path
    public void MarkGraphicDirty()
    {
        _dirtyFlags |= RectDirty.Rect;
        ResolveCanvas()?.MarkDirty(this);
    }

    // scoped = re-lay-out only the nearest built chunk subtree, for self-contained changes like a slider handle
    // false = recompute the whole canvas layout, for structure changes
    private void SignalLayoutDirty(bool scoped)
    {
        MarkLayoutSelfDirty();
        var canvas = ResolveCanvas();
        if (canvas == null)
            return;
        if (scoped)
            canvas.MarkLayoutDirty(this);
        else
            canvas.MarkLayoutDirty();
    }

    private Canvas? ResolveCanvas()
    {
        if (_registeredCanvas != null)
            return _registeredCanvas;
        for (var s = Slot; s != null; s = s.Parent)
        {
            var canvas = s.GetComponent<Canvas>();
            if (canvas != null)
                return canvas;
        }
        return null;
    }

    public bool LayoutSubtreeDirty => _layoutSelfDirty || _descendantLayoutDirty;

    internal void ClearLayoutDirty()
    {
        _layoutSelfDirty = false;
        _descendantLayoutDirty = false;
    }

    // bubble a descendant-changed flag up so the cached-layout pass cant skip a containing ancestor. stops at the
    // first flagged ancestor so its amortized cheap -xlinka
    private void MarkLayoutSelfDirty()
    {
        _layoutSelfDirty = true;
        for (var s = Slot?.Parent; s != null; s = s.Parent)
        {
            var rt = s.GetComponent<RectTransform>();
            if (rt == null)
                continue;
            if (rt._descendantLayoutDirty)
                break;
            rt._descendantLayoutDirty = true;
        }
    }

    private void BubbleMetricsDirty(bool h, bool v)
    {
        if (h) _metricsDirtyH = true;
        if (v) _metricsDirtyV = true;
        for (var s = Slot?.Parent; s != null; s = s.Parent)
        {
            var rt = s.GetComponent<RectTransform>();
            if (rt == null)
                continue;
            bool needH = h && !rt._metricsDirtyH;
            bool needV = v && !rt._metricsDirtyV;
            if (!needH && !needV)
                break;
            if (needH) rt._metricsDirtyH = true;
            if (needV) rt._metricsDirtyV = true;
        }
    }

    // whether anything sizes or places a rect from this ones metrics, a fitter on this slot or a layout or scroll
    // sizer on the parent, only those read a childs metrics. the canvas root counts as read
    internal bool MetricsRead()
    {
        var slot = Slot;
        var parent = slot?.Parent;
        if (slot == null || parent == null || slot.GetComponent<Canvas>() != null || parent.GetComponent<RectTransform>() == null)
            return true;
        var fitter = slot.GetComponent<Helio.UI.Layout.SizeToContent>();
        if (fitter != null && fitter.Enabled.Value)
            return true;
        foreach (var component in parent.Components)
        {
            if (component is LayoutController layout && layout.Enabled.Value)
                return true;
            if (component is Helio.UI.Layout.ScrollContentSizer)
                return true;
        }
        return false;
    }

    // metrics moved where nothing reads them so no relayout and no bubbling, just the cache marked stale and the path
    // to it kept open, so a reader that turns up later measures afresh -xlinka
    internal void MarkMetricsStale()
    {
        _metricsDirtyH = true;
        _metricsDirtyV = true;
        MarkLayoutSelfDirty();
    }

    public bool MetricsDirty(LayoutDirection direction)
        => direction == LayoutDirection.Horizontal ? _metricsDirtyH : _metricsDirtyV;

    public bool MetricsValid => _metricsValid;

    // valid only after the measure pass, check MetricsValid
    public AxisSizes GetMeasuredMetrics(LayoutDirection direction)
        => direction == LayoutDirection.Horizontal ? _measuredHorizontal : _measuredVertical;

    internal void SetMeasuredMetrics(LayoutDirection direction, in AxisSizes metrics)
    {
        if (direction == LayoutDirection.Horizontal)
        {
            _measuredHorizontal = metrics;
            _metricsDirtyH = false;
        }
        else
        {
            _measuredVertical = metrics;
            _metricsDirtyV = false;
        }
        _metricsValid = true;
    }

    // a graphic moved inside a built chunk has to re-mesh, ChunkMoved only watches the chunk roots rect
    // equality-gated so idle passes and scrolling cost nothing -xlinka
    internal void SetArrangedRect(in Rect placed)
    {
        _placedRect = placed;
        var rect = placed;
        if (_blend != null)
        {
            rect = _blend.Blend(placed);
            _registeredCanvas?.NoteBlended(this);
        }
        if (_arrangedRect.Equals(rect))
            return;
        bool widthChanged = _arrangedRect.width != rect.width;
        _arrangedRect = rect;
        _registeredCanvas?.MarkDirty(this);
        if (widthChanged)
            _registeredCanvas?.NoteWidthChanged(this);
    }
    internal void SetRegisteredCanvas(Canvas? canvas) => _registeredCanvas = canvas;
    internal void SetRectParent(RectTransform? parent) => _rectParent = parent;
    internal void AddRectChild(RectTransform child) => _rectChildren.Add(child);
    internal void RemoveRectChild(RectTransform child) => _rectChildren.Remove(child);
    internal void ClearRectChildren() => _rectChildren.Clear();
    internal RectDirty DirtyFlags => _dirtyFlags;
    internal void ClearDirtyFlags(RectDirty mask) => _dirtyFlags &= ~mask;
}
