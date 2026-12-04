// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Helio.UI.Layout;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

internal sealed class DashScrollbar
{
    public const float Width = 18f;

    // before layout the viewport is the default 100x100, sizing off it scrolls short forms into nothing, cheers -xlinka
    private const float LaidOutViewportFloor = 100f;
    private const float MinHandleHeight = 30f;
    private const float HandleInset = 2f;
    private const int MaxRetries = 30;
    // per second ease of a held handle toward the pointer. the handle is geared to the content, ten pages per handle
    // length
    // so hand shake would jitter the list by rows, eased it reads still and still keeps up
    private const float HandleFollowRate = 18f;

    private readonly Slot _track;
    private readonly RectTransform? _trackRect;
    private readonly RectTransform _handle;

    private ScrollRect? _scroll;
    private RectTransform? _viewport;
    private RectTransform? _content;
    private Action<ScrollRect, float2>? _scrollChanged;
    private Action? _moved;
    private float _pressY;
    private float _pressScroll;
    private float _dragTarget;
    private bool _dragging;
    private int _retries;
    private bool _retryQueued;

    private DashScrollbar(Slot track, RectTransform handle)
    {
        _track = track;
        _trackRect = track.GetComponent<RectTransform>();
        _handle = handle;
    }

    // LayoutElement sized, for a HorizontalLayout scroll area. hiding the track gives its width back to the viewport
    public static DashScrollbar InColumn(Slot area)
    {
        var track = area.AddSlot("Scrollbar");
        track.AttachComponent<RectTransform>();
        var element = track.AttachComponent<LayoutElement>();
        element.MinWidth.Value = Width;
        element.PreferredWidth.Value = Width;
        element.FlexibleWidth.Value = 0f;
        element.FlexibleHeight.Value = 1f;
        return Build(track);
    }

    // right-edge anchored, for pages that place the viewport by hand. caller keeps the viewport clear of the track
    // the inset stays when the track hides, rows reflowing sideways at the fit threshold look like a glitch
    public static DashScrollbar OnRightEdge(Slot host, float right, float top, float bottom)
    {
        var track = SettingsUI.Child(host, "Scrollbar", new float2(1f, 0f), new float2(1f, 1f),
            new float2(-(right + Width), bottom), new float2(-right, -top));
        return Build(track);
    }

    private static DashScrollbar Build(Slot track)
    {
        SettingsUI.Panel(track, DashTheme.Surface, DashTheme.Outline, DashTheme.RadiusControl);

        var handleSlot = track.AddSlot("Handle");
        var handle = handleSlot.AttachComponent<RectTransform>();
        handle.AnchorMin.Value = new float2(0f, 1f);
        handle.AnchorMax.Value = new float2(1f, 1f);
        handle.OffsetMin.Value = new float2(HandleInset, -(MinHandleHeight * 2f));
        handle.OffsetMax.Value = new float2(-HandleInset, 0f);
        var handlePanel = SettingsUI.Panel(handleSlot, DashTheme.Accent, color.Transparent, DashTheme.RadiusControl);

        var bar = new DashScrollbar(track, handle);

        // handle is the drag target, the viewport's ScrollRect already takes content drag and the wheel
        var interaction = CreateHandleInteraction(handleSlot, handlePanel.Color);
        interaction.Pressed += bar.OnPress;
        interaction.Dragged += bar.OnDrag;
        interaction.Released += bar.OnRelease;
        return bar;
    }

    // drag closures dont travel with the slots so rehook on a saved track. null when its not one of these
    public static DashScrollbar? Adopt(Slot? track)
    {
        var handleSlot = track?.FindChild("Handle", recursive: false);
        var handle = handleSlot?.GetComponent<RectTransform>();
        var interaction = handleSlot?.GetComponent<PointerElement>();
        if (track == null || handle == null || interaction == null)
            return null;
        var bar = new DashScrollbar(track, handle);
        interaction.Pressed += bar.OnPress;
        interaction.Dragged += bar.OnDrag;
        interaction.Released += bar.OnRelease;
        return bar;
    }

    internal static PointerElement CreateHandleInteraction(Slot handle, IField<color> tint)
    {
        var interaction = handle.AttachComponent<PointerElement>();
        var driver = interaction.AddStateTint(tint, tint.Value, TintBlend.Replace);
        driver.HoverColor.Value = DashTheme.AccentHover;
        driver.PushedColor.Value = DashTheme.AccentPressed;
        driver.DisabledColor.Value = DashTheme.TextMuted;
        driver.Apply(interaction);
        return interaction;
    }

    // moved runs after the bar changes the scroll, so the screen can dirty its canvas
    // the ScrollRect's own event covers every other change
    public void Bind(ScrollRect? scroll, RectTransform? viewport, RectTransform? content, Action? moved = null)
    {
        if (_scroll != null && _scrollChanged != null && !_scroll.IsDestroyed)
            _scroll.ScrollChanged -= _scrollChanged;

        _scroll = scroll;
        _viewport = viewport;
        _content = content;
        _moved = moved;
        _retries = 0;
        _retryQueued = false;

        if (_scroll == null)
            return;
        _scrollChanged = (_, _) => Refresh();
        _scroll.ScrollChanged += _scrollChanged;
    }

    private void OnPress(UIInteractionContext context)
    {
        _scroll?.StopScrolling();
        _pressY = context.LocalPoint.y;
        _pressScroll = _scroll?.AbsolutePosition.y ?? 0f;
        _dragTarget = _pressScroll;
        _dragging = false;
    }

    private void OnDrag(UIInteractionContext context)
    {
        if (!Measure(out float viewportHeight, out float contentHeight))
            return;
        float maxScroll = MathF.Max(0f, contentHeight - viewportHeight);
        if (maxScroll <= 0f)
            return;
        float track = TrackHeight(viewportHeight);
        float travel = track - HandleHeight(track, viewportHeight, contentHeight);
        if (travel <= 0f)
            return;

        // handle down with local Y decreasing scrolls content down
        float deltaY = context.LocalPoint.y - _pressY;
        float scrolled = _pressScroll - deltaY * (maxScroll / travel);
        _dragTarget = System.Math.Clamp(scrolled, 0f, maxScroll);
        _dragging = true;
        float shown = Follow(_scroll!.AbsolutePosition.y, _dragTarget, _scroll.World);
        _scroll.AbsolutePosition = new float2(0f, System.Math.Clamp(shown, 0f, maxScroll));
        Refresh();
        _moved?.Invoke();
    }

    // on release the list lands where the last drag frame put it, the release point carries the let-go jolt
    private void OnRelease(UIInteractionContext context)
    {
        if (!_dragging)
            return;
        _dragging = false;
        if (_scroll == null || _scroll.IsDestroyed || !Measure(out float viewportHeight, out float contentHeight))
            return;
        float maxScroll = MathF.Max(0f, contentHeight - viewportHeight);
        _scroll.AbsolutePosition = new float2(0f, System.Math.Clamp(_dragTarget, 0f, maxScroll));
        Refresh();
        _moved?.Invoke();
    }

    // mouse holds still, only a headset eases
    internal static float Follow(float shown, float target, World? world)
    {
        float dt = world?.Time.Delta ?? 0f;
        if (dt <= 0f || Engine.Current?.InputInterface?.IsVRActive != true)
            return target;
        return shown + (target - shown) * (1f - MathF.Exp(-HandleFollowRate * dt));
    }

    // safe every frame, all writes underneath are equality gated
    public void Refresh()
    {
        if (_scroll == null || _track == null || _track.IsDestroyed || _handle == null || _handle.IsDestroyed)
            return;
        if (!Measure(out float viewportHeight, out float contentHeight))
        {
            // no real rects from layout yet, retry next frame, bounded so a tiny or broken panel can't churn forever
            // one retry in flight, a screen calling this from its tick would queue a new one every frame -xlinka
            if (!_retryQueued && _retries++ < MaxRetries)
            {
                _retryQueued = true;
                _track.World?.RunInUpdates(1, RetryRefresh);
            }
            return;
        }

        float maxScroll = MathF.Max(0f, contentHeight - viewportHeight);
        if (maxScroll <= 0.5f)
        {
            if (_track.ActiveSelf.Value)
                _track.ActiveSelf.Value = false;
            if (_scroll.NormalizedPosition.y != 0f)
                _scroll.NormalizedPosition = float2.Zero;
            return;
        }
        if (!_track.ActiveSelf.Value)
            _track.ActiveSelf.Value = true;
        // a just-shown track has no rect until the next layout pass
        if ((_trackRect?.ArrangedRect.height ?? 0f) <= MinHandleHeight)
        {
            if (!_retryQueued && _retries++ < MaxRetries)
            {
                _retryQueued = true;
                _track.World?.RunInUpdates(1, RetryRefresh);
            }
            return;
        }
        _retries = 0;

        float track = TrackHeight(viewportHeight);
        float handleHeight = HandleHeight(track, viewportHeight, contentHeight);
        float fraction = System.Math.Clamp(_scroll.AbsolutePosition.y / maxScroll, 0f, 1f);
        float offset = fraction * (track - handleHeight);
        SettingsUI.SetOffsets(_handle, new float2(HandleInset, -(offset + handleHeight)),
            new float2(-HandleInset, -offset));
    }

    private void RetryRefresh()
    {
        _retryQueued = false;
        Refresh();
    }

    // never less than the scroll's own range. a list that pins its height tells the scroll at once and its rect a
    // layout pass later, read off the rect alone the bar pulled a growing chat up by every new line - xlinka
    private bool Measure(out float viewportHeight, out float contentHeight)
    {
        viewportHeight = _viewport?.ArrangedRect.height ?? 0f;
        contentHeight = _content?.ArrangedRect.height ?? 0f;
        if (_scroll == null || _scroll.IsDestroyed || !(viewportHeight > LaidOutViewportFloor) || !(contentHeight > 0f))
            return false;
        contentHeight = MathF.Max(contentHeight, viewportHeight + _scroll.ScrollRange.y);
        return true;
    }

    // handle size and travel come from the track, which can be shorter than the viewport, inspector jump caps at the
    // ends
    // sized off the viewport it runs past the track end onto the bottom cap -xlinka
    private float TrackHeight(float viewportHeight)
    {
        float height = _trackRect?.ArrangedRect.height ?? 0f;
        return height > MinHandleHeight ? height : viewportHeight;
    }

    private static float HandleHeight(float trackHeight, float viewportHeight, float contentHeight)
        => MathF.Min(trackHeight, MathF.Max(MinHandleHeight, trackHeight * (viewportHeight / contentHeight)));
}
