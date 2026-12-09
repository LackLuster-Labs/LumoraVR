// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using Lumora.Core;
using Lumora.Core.Assets;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.UI;
using Lumora.Core.Math;

namespace Helio.UI;

[ComponentCategory("UI/Helio/Interaction")]
public sealed class CircularSlider : PointerElement, IUIScrollHandler
{
    [Group("Value")]
    public readonly Sync<float> Value = new(0f);
    public readonly Sync<float> Min = new(0f);
    public readonly Sync<float> Max = new(1f);
    public readonly Sync<float> Step = new(0f);
    [Range(0.01f, 100f, exponential: true)]
    public readonly Sync<float> Power = new(1f);
    public readonly Sync<float> DefaultValue = new(0f);
    public readonly FieldDrive<float> ValueDrive = new();
    public readonly SyncDelegate<Action<CircularSlider, float>> ChangeAction = new();
    public readonly SyncDelegate<Action<CircularSlider>> CenterAction = new();

    [Group("Arc and input")]
    [Range(0f, 360f, "F0")]
    public readonly Sync<float> StartAngle = new(120f);
    [Range(1f, 360f, "F0")]
    public readonly Sync<float> SweepAngle = new(300f);
    public readonly Sync<bool> Clockwise = new(true);
    [Range(0f, 0.25f)]
    public readonly Sync<float> EndSnap = new(0.03f);
    public readonly Sync<bool> StopAtEnds = new(true);
    public readonly Sync<bool> DragToSet = new(true);
    public readonly Sync<bool> TurnOnHover = new(false);
    public readonly Sync<bool> ScrollToSet = new(true);
    public readonly Sync<float> ScrollStep = new(0.02f);
    public readonly Sync<bool> ResetOnCenter = new(true);

    [Group("Shape")]
    public readonly Sync<bool> FitToRect = new(true);
    public readonly Sync<float> Radius = new(80f);
    public readonly Sync<float> TrackWidth = new(20f);
    public readonly Sync<float> FillInset = new(3f);
    public readonly Sync<float> HandleRadius = new(11f);
    public readonly Sync<float> HubRadius = new(48f);
    public readonly Sync<float> CornerRadius = new(3f);
    public readonly Sync<float> OutlineWidth = new(1f);
    public readonly Sync<float> EdgeSoftness = new(0.6f);
    [Group("Appearance")]
    public readonly Sync<float> AnimationSpeed = new(24f);
    [Range(0f, 1f)]
    public readonly Sync<float> Opacity = new(1f);
    [Range(0f, 1f)]
    public readonly Sync<float> DisabledOpacity = new(0.45f);
    [Range(0f, 1f)]
    public readonly Sync<float> Emphasis = new(0f);

    [Group("Details")]
    public readonly Sync<bool> ShowHub = new(true);
    public readonly Sync<bool> ShowFocus = new(true);
    [Range(0f, 360f, "F0")]
    public readonly Sync<float> FocusArc = new(28f);
    public readonly Sync<bool> ShowHandle = new(true);
    public readonly Sync<bool> ShowTicks = new(true);
    [Range(2, 128)]
    public readonly Sync<int> TickCount = new(11);
    public readonly Sync<int> MajorTickEvery = new(5);
    public readonly Sync<float> TickLength = new(4f);
    public readonly Sync<float> TickGap = new(4f);
    public readonly Sync<bool> ShowDefault = new(false);
    [Group("Labels")]
    public readonly Sync<bool> ShowTitle = new(true);
    public readonly Sync<bool> ShowValue = new(true);
    public readonly Sync<bool> ShowLimits = new(true);
    public readonly Sync<bool> ShowHint = new(true);
    public readonly Sync<string> Title = new("Value");
    public readonly Sync<string> Hint = new("Turn to set");
    public readonly Sync<bool> Percentage = new(true);
    [Range(0, 6)]
    public readonly Sync<int> DecimalPlaces = new(0);
    public readonly Sync<string> Suffix = new(string.Empty);
    public readonly AssetRef<FontSet> Font;
    public readonly Sync<float> TitleSize = new(8.5f);
    public readonly Sync<float> ValueSize = new(24f);
    public readonly Sync<float> HintSize = new(9.5f);
    public readonly Sync<float> LimitSize = new(8.5f);

    [Group("Colours")]
    public readonly Sync<color> TrackColor = new(DashTheme.Surface);
    public readonly Sync<color> FillColor = new(DashTheme.Accent);
    public readonly Sync<color> HubColor = new(DashTheme.Panel);
    public readonly Sync<color> HandleColor = new(DashTheme.Text);
    public readonly Sync<color> OutlineColor = new(DashTheme.OutlineStrong);
    public readonly Sync<color> TextColor = new(DashTheme.Text);
    public readonly Sync<color> MutedTextColor = new(DashTheme.TextMuted);
    public readonly Sync<color> HintColor = new(DashTheme.TextDim);

    public event Action<CircularSlider, float>? ValueChanged;
    public event Action<CircularSlider>? CenterPressed;

    private readonly ContextMenuDial.Follower _pointer = new();
    private readonly List<ArcSegment> _ticks = new();
    private Slot? _visuals;
    private FontProvider? _fallbackFont;
    private ArcSegment _hub = null!, _focus = null!, _track = null!, _fill = null!, _handle = null!, _dot = null!, _default = null!;
    private Text _title = null!, _value = null!, _hint = null!, _low = null!, _high = null!;
    private bool _dirty = true, _dragging, _centerPressed, _hoverCenter;
    private int _pointerId;
    private int _scrollPointerId;
    private float _scrollRemainder, _scrollLastValue;
    private float _shown;
    private float2 _lastSize;

    public CircularSlider()
    {
        Font = new AssetRef<FontSet>(this);
        ValueDrive.LocalValueOnly = true;
    }

    protected override bool IsClickControl => !DragToSet.Value && !TurnOnHover.Value;
    protected override bool ActsOnPress => IsClickControl && !InReleaseList();
    public bool CenterHovered => Hovered.Value && _hoverCenter;

    private float Minimum => Finite(Min.Value, 0f);
    private float Maximum => Finite(Max.Value, 1f);
    private float CurvePower => System.Math.Clamp(Finite(Power.Value, 1f), 0.01f, 100f);
    private float Start => ContextMenuDial.Wrap(Finite(StartAngle.Value, 120f));
    private float Sweep => System.Math.Clamp(Finite(SweepAngle.Value, 300f), 1f, 360f);
    private float Outer => System.Math.Clamp(Finite(Radius.Value, 80f), 1f, 10000f);
    private float Inner => MathF.Max(0f, Outer - MathF.Max(0f, Finite(TrackWidth.Value, 20f)));
    private float Hub => System.Math.Clamp(Finite(HubRadius.Value, 48f), 0f, Inner);
    private float Knob => System.Math.Clamp(Finite(HandleRadius.Value, 11f), 0f, Outer);
    private float Gap => MathF.Max(0f, Finite(TickGap.Value, 4f));
    private float Tick => MathF.Max(0f, Finite(TickLength.Value, 4f));
    public float NormalizedValue => Normalize(Value.Value);

    public override void OnStart()
    {
        base.OnStart();
        EnsureVisuals();
        _shown = NormalizedValue;
        UpdateOutput();
    }

    public override void OnChanges()
    {
        base.OnChanges();
        _dirty = true;
        UpdateOutput();
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        EnsureVisuals();
        if (_visuals == null || RectTransform == null)
            return;
        var rect = RectTransform.ArrangedRect;
        var size = new float2(rect.width, rect.height);
        float wanted = NormalizedValue;
        float speed = MathF.Max(0f, Finite(AnimationSpeed.Value, 24f));
        float next = speed == 0f || MathF.Abs(wanted - _shown) < 0.0001f
            ? wanted : _shown + (wanted - _shown) * (1f - MathF.Exp(-MathF.Max(0f, delta) * speed));
        if (_dirty || next != _shown || size != _lastSize)
        {
            _shown = next;
            _lastSize = size;
            _dirty = false;
            Draw();
        }
    }

    public override void OnEnabled()
    {
        base.OnEnabled();
        if (_visuals != null && !_visuals.IsDestroyed) _visuals.ActiveSelf.Value = true;
        _dirty = true;
    }

    public override void OnDisabled()
    {
        _dragging = _centerPressed = _hoverCenter = false;
        _scrollRemainder = 0f;
        if (_visuals != null && !_visuals.IsDestroyed) _visuals.ActiveSelf.Value = false;
        base.OnDisabled();
    }

    public override void OnDestroy()
    {
        if (_visuals != null && !_visuals.IsDestroyed) _visuals.Destroy();
        _visuals = null;
        base.OnDestroy();
    }

    public void SetAction(Action<CircularSlider, float>? action)
    {
        if (action?.Target is IWorldElement) ChangeAction.Target = action;
        else if (action != null) ValueChanged += action;
    }

    public void SetValue(float value)
    {
        value = Constrain(value);
        if (Value.Value == value) return;
        Value.Value = value;
        UpdateOutput();
        ValueChanged?.Invoke(this, value);
        using (ForeignActionScope(this, ChangeAction.Target?.Target))
            ChangeAction.Target?.Invoke(this, value);
    }

    public void ResetValue() => SetValue(DefaultValue.Value);

    private void UpdateOutput()
    {
        if (ValueDrive.IsLinkValid) ValueDrive.SetValue(Constrain(Value.Value));
    }

    private float Constrain(float value)
    {
        float min = Minimum, max = Maximum;
        value = System.Math.Clamp(Finite(value, min), MathF.Min(min, max), MathF.Max(min, max));
        float step = Finite(Step.Value, 0f);
        if (step > 0f && value != min && value != max)
            value = min + MathF.Round((value - min) / step) * step;
        return System.Math.Clamp(value, MathF.Min(min, max), MathF.Max(min, max));
    }

    private float Normalize(float value)
    {
        float span = Maximum - Minimum;
        float unit = span == 0f ? 0f : ContextMenuDial.Clamp01((Constrain(value) - Minimum) / span);
        return MathF.Pow(unit, CurvePower);
    }

    private float FromNormalized(float unit)
        => Constrain(Minimum + (Maximum - Minimum) * MathF.Pow(ContextMenuDial.Clamp01(unit), 1f / CurvePower));

    private float Scale
    {
        get
        {
            if (!FitToRect.Value || RectTransform == null) return 1f;
            var rect = RectTransform.ArrangedRect;
            float extent = MathF.Max(Outer + Knob + 2f, Outer + Gap + Tick + 7f);
            return MathF.Max(0f, MathF.Min(rect.width, rect.height)) / (2f * extent);
        }
    }

    private float2 Point(in UIInteractionContext context)
    {
        var rect = RectTransform!.ArrangedRect;
        return (context.PointIn(Slot) - new float2(rect.xMin + rect.width * 0.5f, rect.yMin + rect.height * 0.5f))
            / MathF.Max(Scale, 0.0001f);
    }

    public override bool HitsPoint(in float2 point)
    {
        if (RectTransform == null) return false;
        var rect = RectTransform.ArrangedRect;
        var delta = point - new float2(rect.xMin + rect.width * 0.5f, rect.yMin + rect.height * 0.5f);
        float reach = (Outer + Knob) * Scale + MathF.Max(0f, Finite(HitOutset.Value, 0f));
        return delta.x * delta.x + delta.y * delta.y <= reach * reach;
    }

    protected override void OnHoverEnter(in UIInteractionContext context)
    {
        if (_dragging || _centerPressed) return;
        _pointerId = context.PointerId;
        _pointer.Centre();
        UpdateHover(in context);
    }

    protected override void OnHoverMove(in UIInteractionContext context)
    {
        if ((!_dragging && !_centerPressed) || context.PointerId == _pointerId) UpdateHover(in context);
    }

    protected override void OnHoverExit(in UIInteractionContext context)
    {
        _hoverCenter = false;
        _dirty = true;
    }

    private void UpdateHover(in UIInteractionContext context)
    {
        var point = Point(in context);
        bool center = point.x * point.x + point.y * point.y < Hub * Hub;
        if (_hoverCenter != center) _dirty = true;
        _hoverCenter = center;
        if (!TurnOnHover.Value || Pushed.Value) return;
        if (center) _pointer.Centre();
        else Turn(in context);
    }

    protected override void OnPress(in UIInteractionContext context)
    {
        _pointerId = context.PointerId;
        var point = Point(in context);
        _centerPressed = !PressHandedOn && point.x * point.x + point.y * point.y < Hub * Hub;
        _dragging = DragToSet.Value && !_centerPressed;
        _pointer.Centre();
        if (_dragging) Turn(in context);
    }

    protected override void OnDrag(in UIInteractionContext context)
    {
        if (context.PointerId == _pointerId && _dragging && DragToSet.Value) Turn(in context);
    }

    protected override void OnRelease(in UIInteractionContext context)
    {
        if (context.PointerId != _pointerId) return;
        var point = Point(in context);
        bool center = _centerPressed && point.x * point.x + point.y * point.y < Hub * Hub;
        _dragging = _centerPressed = false;
        if (!center || !CanInteract) return;
        if (ResetOnCenter.Value) ResetValue();
        CenterPressed?.Invoke(this);
        using (ForeignActionScope(this, CenterAction.Target?.Target))
            CenterAction.Target?.Invoke(this);
    }

    private void Turn(in UIInteractionContext context)
    {
        var point = Point(in context);
        if (point.x * point.x + point.y * point.y < Hub * Hub) return;
        var unit = _pointer.Point(ContextMenuDial.AngleAt(point.x, point.y), Start, Sweep,
            Clockwise.Value, EndSnap.Value, StopAtEnds.Value);
        if (unit is float value) SetValue(FromNormalized(value));
    }

    public bool HandleScroll(in UIInteractionContext context, in float2 axis)
    {
        if (!CanInteract || !ScrollToSet.Value || !float.IsFinite(axis.y) || axis.y == 0f) return false;
        using var actor = World?.DataModelPermissions?.EnterControlUse(this, context.Actor) ?? default;
        float before = Value.Value;
        float step = MathF.Max(0f, Finite(Step.Value, 0f));
        if (step > 0f)
        {
            if (_scrollPointerId != context.PointerId || _scrollLastValue != before || MathF.Sign(_scrollRemainder) != MathF.Sign(axis.y))
                _scrollRemainder = 0f;
            _scrollPointerId = context.PointerId;
            _scrollLastValue = before;
            _scrollRemainder += axis.y;
            float notches = MathF.Truncate(_scrollRemainder);
            _scrollRemainder -= notches;
            if (notches == 0f) return true;
            SetValue(before + notches * step * (Maximum >= Minimum ? 1f : -1f));
            _scrollLastValue = Value.Value;
        }
        else
            SetValue(FromNormalized(NormalizedValue + axis.y * MathF.Max(0f, Finite(ScrollStep.Value, 0.02f))));
        return Value.Value != before;
    }

    private void EnsureVisuals()
    {
        if (_visuals is { IsDestroyed: false } || Slot == null || Slot.IsDestroyed) return;
        // local children stay out of saves and the inspector tree - xlinka
        _visuals = Slot.AddLocalSlot("Circular slider visuals");
        _visuals.Persistent.Value = false;
        _visuals.ActiveSelf.Value = Enabled.Value;
        Stretch(_visuals.AttachComponent<RectTransform>());
        _fallbackFont = _visuals.AttachComponent<FontProvider>();
        _fallbackFont.URL.Value = DashTheme.FontSemibold;
        _hub = Arc("Hub");
        _focus = Arc("Focus");
        _title = Label("Title");
        _value = Label("Value");
        _hint = Label("Hint");
        _track = Arc("Track");
        _fill = Arc("Fill");
        _low = Label("Minimum");
        _high = Label("Maximum");
        _default = Arc("Default");
        _handle = Arc("Handle");
        _dot = Arc("Handle dot");
        _ticks.Clear();
        _dirty = true;
    }

    private ArcSegment Arc(string name)
    {
        var slot = _visuals!.AddSlot(name);
        Stretch(slot.AttachComponent<RectTransform>());
        var arc = slot.AttachComponent<ArcSegment>();
        arc.HitTarget.Value = false;
        arc.OutlineThickness.Value = 0f;
        arc.Tint.Value = color.Transparent;
        return arc;
    }

    private Text Label(string name)
    {
        var slot = _visuals!.AddSlot(name);
        slot.AttachComponent<RectTransform>();
        var text = slot.AttachComponent<Text>();
        text.HitTarget.Value = false;
        text.Color.Value = color.Transparent;
        text.RichText.Value = false;
        text.WordWrap.Value = true;
        text.AutoSizeHorizontal.Value = text.AutoSizeVertical.Value = true;
        text.ClipToRect.Value = true;
        text.HorizontalAlignment.Value = TextHorizontalAlignment.Center;
        text.VerticalAlignment.Value = TextVerticalAlignment.Middle;
        return text;
    }

    private void Draw()
    {
        float scale = Scale;
        float opacity = ContextMenuDial.Clamp01(Opacity.Value) * (CanInteract ? 1f : ContextMenuDial.Clamp01(DisabledOpacity.Value));
        float grip = MathF.Max(ContextMenuDial.Clamp01(Emphasis.Value), Pushed.Value ? 1f : Hovered.Value ? 0.4f : 0f);
        var accent = Faded(FillColor.Value, opacity);
        var text = Faded(TextColor.Value, opacity);
        var muted = Faded(MutedTextColor.Value, opacity);
        float arcStart = Clockwise.Value ? Start : Start - Sweep;
        float fillStart = Clockwise.Value ? Start : Start - Sweep * _shown;
        float angle = ContextMenuDial.AngleOf(_shown, Start, Sweep, Clockwise.Value);
        float inset = System.Math.Clamp(Finite(FillInset.Value, 3f), 0f, (Outer - Inner) * 0.5f);
        Paint(_hub, 0f, Hub, 0f, 360f, Faded(HubColor.Value, ShowHub.Value ? opacity : 0f), OutlineWidth.Value);
        float focusArc = System.Math.Clamp(Finite(FocusArc.Value, 28f), 0f, 360f);
        Paint(_focus, Hub + 2.5f, Hub + 5f, angle - focusArc * 0.5f, focusArc,
            Faded(accent, ShowFocus.Value ? 0.35f + grip * 0.65f : 0f));
        Paint(_track, Inner, Outer, arcStart, Sweep, Faded(TrackColor.Value, opacity), OutlineWidth.Value);
        Paint(_fill, Inner + inset, Outer - inset, fillStart, Sweep * _shown, accent);
        float2 handle = Direction(angle) * ((Inner + Outer) * 0.5f) * scale;
        Center(_handle.RectTransform!, handle, float2.One * (Knob + 4f) * 2f * scale);
        Center(_dot.RectTransform!, handle, float2.One * (Knob + 4f) * 2f * scale);
        Paint(_handle, 0f, Knob + grip * 2f, 0f, 360f, Faded(HandleColor.Value, ShowHandle.Value ? opacity : 0f), OutlineWidth.Value * 2f);
        Paint(_dot, 0f, Knob * 0.36f + grip, 0f, 360f, ShowHandle.Value ? accent : color.Transparent);

        int count = ShowTicks.Value ? System.Math.Clamp(TickCount.Value, 2, 128) : 0;
        while (_ticks.Count > count) { _ticks[^1].Slot.Destroy(); _ticks.RemoveAt(_ticks.Count - 1); }
        while (_ticks.Count < count) _ticks.Add(Arc("Tick"));
        for (int i = 0; i < count; i++)
        {
            float at = i / (float)(count - 1);
            bool major = i % System.Math.Max(1, MajorTickEvery.Value) == 0;
            float width = (major ? 1.6f : 1.1f) / MathF.Max(Outer + Gap, 1f) * (180f / MathF.PI);
            Paint(_ticks[i], Outer + Gap, Outer + Gap + Tick + (major ? 3f : 0f),
                ContextMenuDial.AngleOf(at, Start, Sweep, Clockwise.Value) - width * 0.5f, width,
                at <= _shown && _shown > 0f ? accent : Faded(muted, 0.6f), corner: 0f);
        }
        Center(_default.RectTransform!, Direction(ContextMenuDial.AngleOf(Normalize(DefaultValue.Value), Start, Sweep, Clockwise.Value))
            * (Outer + Gap + Tick + 7f) * scale, float2.One * 8f * scale);
        Paint(_default, 0f, 2.4f, 0f, 360f, ShowDefault.Value ? muted : color.Transparent);
        float widthHub = Hub * 1.5f;
        SetLabel(_title, Title.Value, new float2(0f, Hub * 0.5f), new float2(widthHub, Hub * 0.3f), TitleSize.Value, ShowTitle.Value, muted);
        SetLabel(_value, Format(Constrain(Value.Value), Percentage.Value), new float2(0f, 1f), new float2(Hub * 1.75f, Hub * 0.65f), ValueSize.Value, ShowValue.Value, text);
        SetLabel(_hint, Hint.Value, new float2(0f, -Hub * 0.5f), new float2(widthHub, Hub * 0.32f), HintSize.Value, ShowHint.Value, Faded(HintColor.Value, opacity));
        float way = Clockwise.Value ? 1f : -1f;
        SetLabel(_low, Format(Minimum, Percentage.Value, true), Direction(Start - 17f * way) * (Outer + Gap), new float2(40f, 14f), LimitSize.Value, ShowLimits.Value, muted);
        SetLabel(_high, Format(Maximum, Percentage.Value, true), Direction(Start + (Sweep + 17f) * way) * (Outer + Gap), new float2(40f, 14f), LimitSize.Value, ShowLimits.Value, muted);
    }

    private void Paint(ArcSegment arc, float inner, float outer, float start, float length, color tint, float outline = 0f, float? corner = null)
    {
        float scale = Scale;
        arc.InnerRadius.Value = inner * scale;
        arc.OuterRadius.Value = outer * scale;
        arc.AngleStart.Value = ContextMenuDial.Wrap(start);
        arc.ArcLength.Value = length;
        arc.Tint.Value = tint;
        arc.OutlineThickness.Value = MathF.Max(0f, Finite(outline, 0f)) * scale;
        arc.OutlineColor.Value = Faded(OutlineColor.Value, tint.a);
        arc.CornerRadius.Value = MathF.Max(0f, Finite(corner ?? CornerRadius.Value, 0f)) * scale;
        arc.EdgeSoftness.Value = MathF.Max(0f, Finite(EdgeSoftness.Value, 0.6f)) * scale;
    }

    private void SetLabel(Text label, string content, float2 at, float2 size, float fontSize, bool show, color tint)
    {
        Center(label.RectTransform!, at * Scale, size * Scale);
        label.Font.Target = Font.Target ?? _fallbackFont;
        label.Content.Value = content ?? string.Empty;
        label.Size.Value = MathF.Max(1f, Finite(fontSize, 10f) * Scale);
        label.AutoSizeFloor.Value = label.Size.Value * 0.65f;
        label.Color.Value = show ? tint : color.Transparent;
    }

    private string Format(float value, bool percentage, bool limit = false)
    {
        if (percentage)
        {
            float span = Maximum - Minimum;
            value = span == 0f ? 0f : (value - Minimum) / span * 100f;
        }
        string number = value.ToString("F" + System.Math.Clamp(DecimalPlaces.Value, 0, 6), CultureInfo.InvariantCulture);
        return number + (percentage ? limit ? string.Empty : "%" : Suffix.Value ?? string.Empty);
    }

    private static float Finite(float value, float fallback) => float.IsFinite(value) ? value : fallback;
    private static color Faded(color value, float opacity) => new(value.r, value.g, value.b, value.a * opacity);
    private static float2 Direction(float angle) => new(MathF.Cos(angle * MathF.PI / 180f), -MathF.Sin(angle * MathF.PI / 180f));
    private static void Stretch(RectTransform rect)
    {
        rect.AnchorMin.Value = float2.Zero;
        rect.AnchorMax.Value = float2.One;
        rect.OffsetMin.Value = rect.OffsetMax.Value = float2.Zero;
    }
    private static void Center(RectTransform rect, float2 at, float2 size)
    {
        rect.AnchorMin.Value = rect.AnchorMax.Value = new float2(0.5f, 0.5f);
        rect.OffsetMin.Value = at - size * 0.5f;
        rect.OffsetMax.Value = at + size * 0.5f;
    }
}
