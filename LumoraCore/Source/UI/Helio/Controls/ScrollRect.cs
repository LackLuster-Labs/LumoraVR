// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI.Layout;
using Lumora.Core;
using Lumora.Core.Math;

namespace Helio.UI;

[ComponentCategory("UI/Helio/Interaction")]
public sealed class ScrollRect : PointerElement, IUIScrollHandler
{
    public readonly SyncRef<RectTransform> Content;
    // normalized 0..1 per axis, holds its place across resizes. field name Scroll stays for wire compatibility
    // pixels via AbsolutePosition -xlinka
    public readonly Sync<float2> Scroll;
    public readonly Sync<float2> ScrollSensitivity;

    // for sideways-only strips with no vertical travel, like the session strip in the world browser, wheel y notches
    // drive x
    // drag and programmatic scrolling unaffected -xlinka
    public readonly Sync<bool> WheelScrollsHorizontal;

    // drag-scrolled lists are mostly rows so drags mostly start on one. buttons and toggles in the content act on
    // release, never once the scroll took the drag
    // starting a scroll on a row doesn't open, flip or remove it. rows added later follow
    public readonly Sync<bool> RowsActOnRelease;

    public readonly SyncRef<RectTransform> Viewport;
    public readonly Sync<LayoutAlignment> HorizontalAlignment;
    public readonly Sync<LayoutAlignment> VerticalAlignment;

    // RectTransform is still 100x100 before layout so content - 100 can shove it outside the stale clip rect
    // dont scroll against that shit reject viewports at or below this floor until the next cycle reruns ApplyScroll - xlinka
    private const float UnlaidViewportFloor = 100f;

    // units per wheel notch, both axes
    private const float NotchStep = 24f;

    // wheel notches and stick axes accumulate a target, the shown position follows it
    // ~95% of the distance in 120 ms, frame rate independent
    private const float ScrollFollowRate = 25f;
    private const float ScrollSnapDistance = 0.1f;
    private float2 _scrollTarget;
    private bool _smoothing;
    private bool _writingScroll;

    private float2 _pressPoint;
    private float2 _pressAbsolute;

    // last known excess, content - viewport, per axis. fallback only for frames where the rects cant be read,
    // everything else uses ScrollableExcess() -xlinka
    private float2 _excess;

    // virtualised list content height, see SetContentExtent. negative = unset, use the measured content rect -xlinka
    private float _contentExtent = -1f;

    // content's own graphic chunk. render-offset scrolling moves this chunk, mesh baked once, no re-tessellation, so
    // big lists scroll cheap -xlinka
    private DrawBatchRoot? _contentRoot;
    private bool _scrollSetupDone;

    public event Action<ScrollRect, float2>? ScrollChanged;

    // off the end a list growing or shrinking under the view keeps the same lines in view, at the end it stays at the
    // end. heights told through SetContentExtent only - xlinka
    public bool HoldsPlace { get; set; }

    // units each axis can scroll, content past the viewport, read live
    public float2 ScrollRange => ScrollableExcess();

    public ScrollRect()
    {
        Content = new SyncRef<RectTransform>(this);
        Scroll = new Sync<float2>(this, float2.Zero);
        Scroll.MarkUiState();
        ScrollSensitivity = new Sync<float2>(this, float2.One);
        WheelScrollsHorizontal = new Sync<bool>(this, false);
        RowsActOnRelease = new Sync<bool>(this, false);
        Viewport = new SyncRef<RectTransform>(this);
        HorizontalAlignment = new Sync<LayoutAlignment>(this, LayoutAlignment.Start);
        VerticalAlignment = new Sync<LayoutAlignment>(this, LayoutAlignment.Start);
    }

    public override void OnAwake()
    {
        base.OnAwake();
        Scroll.OnChanged += _ => { if (!_writingScroll) StopScrolling(); };
        Content.OnChanged += _ => ResetScrollContent();
        Viewport.OnChanged += _ => ResetScrollContent();
        Slot.ActiveChanged += OnScrollActiveChanged;
    }

    public override void OnDestroy()
    {
        Slot.ActiveChanged -= OnScrollActiveChanged;
        base.OnDestroy();
    }

    public override void OnDisabled()
    {
        StopScrolling();
        base.OnDisabled();
    }

    private void OnScrollActiveChanged(Slot slot)
    {
        if (!slot.IsActive)
            StopScrolling();
    }

    private void ResetScrollContent()
    {
        StopScrolling();
        _contentRoot = null;
        _scrollSetupDone = false;
    }

    public void StopScrolling() => _smoothing = false;

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (!_smoothing)
            return;
        if (!CanInteract || MovingRect is not { IsDestroyed: false })
        {
            StopScrolling();
            return;
        }
        if (!(delta > 0f) || !float.IsFinite(delta))
            return;

        var excess = ScrollableExcess();
        var shown = Scroll.Value;
        if (excess.x <= 0f) _scrollTarget.x = shown.x;
        if (excess.y <= 0f) _scrollTarget.y = shown.y;
        float follow = 1f - MathF.Exp(-ScrollFollowRate * delta);
        var next = shown + (_scrollTarget - shown) * follow;
        if (MathF.Abs((_scrollTarget.x - next.x) * excess.x) <= ScrollSnapDistance) next.x = _scrollTarget.x;
        if (MathF.Abs((_scrollTarget.y - next.y) * excess.y) <= ScrollSnapDistance) next.y = _scrollTarget.y;
        _smoothing = next != _scrollTarget;
        SetNormalized(next, animated: true);
    }

    // frame/moving rects = this slot + Content, or Viewport + this slot
    private bool OnContent => Viewport.Target != null;
    private RectTransform? FrameRect => Viewport.Target ?? RectTransform;
    private RectTransform? MovingRect => Viewport.Target != null ? RectTransform : Content.Target;

    private float2 ContentShift(in float2 absolute)
    {
        if (Viewport.Target is not { } frame || RectTransform is not { } moving)
            return new float2(-absolute.x, absolute.y);
        var view = frame.ArrangedRect;
        var content = moving.ArrangedRect;
        float spareX = content.width - view.width;
        float spareY = content.height - view.height;
        float leadX = spareX > 0f ? spareX : HorizontalAlignment.Value switch
        {
            LayoutAlignment.Start => 0f,
            LayoutAlignment.End => spareX,
            _ => spareX * 0.5f,
        };
        float leadY = spareY > 0f ? spareY : VerticalAlignment.Value switch
        {
            LayoutAlignment.Start => spareY,
            LayoutAlignment.End => 0f,
            _ => spareY * 0.5f,
        };
        return new float2(view.xMin - leadX + absolute.x - content.xMin, view.yMin - leadY + absolute.y - content.yMin);
    }

    // normalized 0..1 scroll position, the persisted value, clamped on set
    public float2 NormalizedPosition
    {
        get => Scroll.Value;
        set => SetNormalized(new float2(Clamp01(value.x), Clamp01(value.y)));
    }

    // pixels = normalized * scrollable excess. set converts back against the live excess and a zero-excess axis keeps
    // its value, no divide by zero
    public float2 AbsolutePosition
    {
        get
        {
            var excess = ScrollableExcess();
            return new float2(Scroll.Value.x * excess.x, Scroll.Value.y * excess.y);
        }
        set
        {
            var excess = ScrollableExcess();
            SetNormalized(new float2(
                excess.x > 0f ? Clamp01(value.x / excess.x) : Scroll.Value.x,
                excess.y > 0f ? Clamp01(value.y / excess.y) : Scroll.Value.y));
        }
    }

    // beats the measured height, the pinning list is the rects only writer and a scoped relayout never runs the pass
    // without it a parked scroll draws at one offset with rows realized for another and you get a blank band -xlinka
    public void SetContentExtent(float height)
    {
        if (height < 0f)
            height = 0f;
        if (_contentExtent == height)
            return;
        _contentExtent = height;

        // same normalized position over a new range is a different pixel position, redraw the content where the newly
        // realized rows expect it
        var before = _excess;
        var after = ScrollableExcess();
        if (after == before)
            return;
        if (HoldsPlace)
            HoldPlace(before.y, after.y);
        ApplyScrollNow();
    }

    // shown place and an easing wheel's target keep the same distance from the top, the wheel keeps easing - xlinka
    private void HoldPlace(float before, float after)
    {
        if (!(before > 0f) || !(after > 0f))
            return;
        float scale = before / after;
        if (_smoothing && _scrollTarget.y < 1f)
            _scrollTarget.y = Clamp01(_scrollTarget.y * scale);
        var shown = Scroll.Value;
        if (shown.y >= 1f)
            return;
        _writingScroll = true;
        try
        {
            Scroll.Value = new float2(shown.x, Clamp01(shown.y * scale));
        }
        finally
        {
            _writingScroll = false;
        }
    }

    // read live rects, a page height write takes the scoped path which never re-runs the canvases scroll pass
    // a stale range clamps the wheel and deadlocks cause a scroll that cant move dirties no layout, fun -xlinka
    private float2 ScrollableExcess()
    {
        var viewport = FrameRect;
        var content = MovingRect;
        if (viewport == null || content == null)
            return _excess;

        var viewportRect = viewport.ArrangedRect;
        var contentRect = content.ArrangedRect;
        if (viewportRect.IsEmpty || contentRect.IsEmpty)
            return _excess;
        // same unlaid-viewport guard as ApplyScroll, see UnlaidViewportFloor
        if (viewportRect.width <= UnlaidViewportFloor || viewportRect.height <= UnlaidViewportFloor)
            return _excess;

        float contentHeight = _contentExtent >= 0f ? _contentExtent : contentRect.height;
        _excess = new float2(
            MathF.Max(0f, contentRect.width - viewportRect.width),
            MathF.Max(0f, contentHeight - viewportRect.height));
        return _excess;
    }

    public override void OnChanges()
    {
        base.OnChanges();
        if (!CanInteract)
            StopScrolling();
        ApplyScrollNow();
    }

    // slides the content chunk's clip_offset, no rebuild or re-tessellation
    // only forces a layout pass on the first scroll when the content chunk isn't built yet, so ApplyScroll has a
    // baked chunk to place -xlinka
    private void ApplyScrollNow()
    {
        var canvas = FindCanvas();
        if (canvas == null)
            return;
        EnsureScrollSetup();
        // content slides left/up when scrolling right/down, same sign as the rebuild path in ApplyScroll
        var absolute = AbsolutePosition;
        if (_contentRoot != null && canvas.ApplyScrollOffset(_contentRoot, ContentShift(absolute)))
            return;
        canvas.MarkLayoutDirty();
    }

    // once, content gets its own graphic chunk so render-offset scrolling moves it as one unit
    private void EnsureScrollSetup()
    {
        if (_scrollSetupDone)
            return;
        var contentSlot = MovingRect?.Slot;
        if (contentSlot == null)
            return;
        _contentRoot = contentSlot.GetComponent<DrawBatchRoot>() ?? contentSlot.AttachComponent<DrawBatchRoot>();
        _contentRoot.ScrollContent = true;
        _scrollSetupDone = true;
    }

    private Canvas? FindCanvas()
    {
        for (var slot = Slot; slot != null; slot = slot.Parent)
        {
            var canvas = slot.GetComponent<Canvas>();
            if (canvas != null)
                return canvas;
        }
        return null;
    }

    protected override void OnPress(in UIInteractionContext context)
    {
        StopScrolling();
        // viewport space not raw canvas space. in a nested scroll the outer offset can move mid-gesture from a wheel
        // or second pointer and a raw anchor would jump this drag by the outer delta
        // same space on both ends so the delta is pure pointer motion -xlinka
        _pressPoint = context.PointIn(DragSpace);
        _pressAbsolute = AbsolutePosition;
    }

    // a scroll on its own content moves with its own offset. measured on this slot, the scroll so far gets subtracted
    // every frame and the content flips between pointer and press point
    // the parent keeps every outer scroll and drops only this one
    private Slot? DragSpace => OnContent ? Slot?.Parent ?? Slot : Slot;

    protected override void OnDrag(in UIInteractionContext context)
    {
        var delta = context.PointIn(DragSpace) - _pressPoint;
        var sensitivity = ScrollSensitivity.Value;
        if (OnContent)
        {
            AbsolutePosition = new float2(_pressAbsolute.x + delta.x * sensitivity.x, _pressAbsolute.y + delta.y * sensitivity.y);
            return;
        }
        // canvas y is up, scroll runs down the page, so dragging down scrolls toward the top and the content stays
        // under the pointer
        AbsolutePosition = new float2(
            _pressAbsolute.x - delta.x * sensitivity.x,
            _pressAbsolute.y + delta.y * sensitivity.y);
    }

    public bool WantsAxis(in UIInteractionContext context)
    {
        var excess = ScrollableExcess();
        return excess.x > 0f || excess.y > 0f;
    }

    public bool HandleScroll(in UIInteractionContext context, in float2 axis) => Step(axis, EngineSettings.ScrollSpeed);

    // autoscroll keeps its own pace, the scroll speed setting is for wheel stick and pad steps -xlinka
    internal bool ProcessAxisUnscaled(in float2 axis) => Step(axis, 1f);

    private bool Step(float2 axis, float speed)
    {
        if (!CanInteract || axis == float2.Zero || !float.IsFinite(axis.x) || !float.IsFinite(axis.y))
        {
            return false;
        }

        var sensitivity = ScrollSensitivity.Value;
        // axis up/right shows what's above/right. a scroll on its content counts x from the right end, so x is
        // flipped
        float stepX = axis.x * sensitivity.x * NotchStep * speed;
        float stepY = axis.y * sensitivity.y * NotchStep * speed;
        float2 offset;
        if (OnContent)
            offset = new float2(-stepX, -stepY);
        else if (WheelScrollsHorizontal.Value)
        {
            // same sign as the vertical path, wheel-down scrolls a strip further right
            offset = new float2(stepX - stepY, 0f);
        }
        else
            offset = new float2(stepX, -stepY);

        var excess = ScrollableExcess();
        var shown = Scroll.Value;
        var before = _smoothing ? _scrollTarget : shown;
        _scrollTarget = new float2(
            AxisTarget(shown.x, before.x, offset.x, excess.x),
            AxisTarget(shown.y, before.y, offset.y, excess.y));
        _smoothing = _scrollTarget != shown;
        // hold the wheel while still easing toward the requested edge. once there, false lets an outer scroll take
        // further movement that way
        return _scrollTarget != before
            || offset.x * (_scrollTarget.x - shown.x) > 0f
            || offset.y * (_scrollTarget.y - shown.y) > 0f;
    }

    private static float AxisTarget(float shown, float target, float offset, float excess)
    {
        if (excess <= 0f)
            return shown;
        // reversing the wheel reverses at once, queued notches dropped
        if (offset * (target - shown) < 0f)
            target = shown;
        return Clamp01(target + offset / excess);
    }

    internal bool ApplyScroll(out RectTransform? content)
    {
        content = MovingRect;
        var viewport = FrameRect;
        if (viewport == null || content == null)
        {
            return false;
        }

        var viewportRect = viewport.ArrangedRect;
        var contentRect = content.ArrangedRect;
        if (viewportRect.IsEmpty || contentRect.IsEmpty)
        {
            return false;
        }

        // viewport still at the 100x100 default, not laid out yet, see UnlaidViewportFloor
        if (viewportRect.width <= UnlaidViewportFloor || viewportRect.height <= UnlaidViewportFloor)
        {
            return false;
        }

        var excess = ScrollableExcess();

        var norm = new float2(Clamp01(Scroll.Value.x), Clamp01(Scroll.Value.y));
        if (norm != Scroll.Value)
        {
            Scroll.Value = norm;
        }

        var absolute = new float2(norm.x * excess.x, norm.y * excess.y);

        EnsureScrollSetup();
        if (_contentRoot != null)
            _contentRoot.RenderOffset = ContentShift(absolute);
        return false;
    }

    private static float Clamp01(float value)
    {
        if (value < 0f) return 0f;
        if (value > 1f) return 1f;
        return value;
    }

    private void SetNormalized(float2 normalized, bool animated = false)
    {
        if (!animated)
            StopScrolling();
        if (Scroll.Value == normalized) return;

        _writingScroll = true;
        try
        {
            Scroll.Value = normalized;
        }
        finally
        {
            _writingScroll = false;
        }
        ScrollChanged?.Invoke(this, AbsolutePosition);
        ApplyScrollNow();
    }
}
