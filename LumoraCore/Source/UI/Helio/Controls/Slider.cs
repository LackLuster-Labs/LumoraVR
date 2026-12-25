// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI.Layout;
using Lumora.Core;
using Lumora.Core.Math;
using Lumora.Core.Networking.Sync;

namespace Helio.UI;

[ComponentCategory("UI/Helio/Interaction")]
public sealed class Slider : PointerElement
{
    public readonly Sync<float> Value;
    public readonly Sync<float> Min;
    public readonly Sync<float> Max;
    public readonly Sync<float> Power;
    [OldName("AnchorOffset")]
    public readonly Sync<float2> HandleBias;
    // horizontal = left to right, vertical = bottom to top. Min can be the larger end, which reverses it
    public readonly Sync<LayoutDirection> Direction;
    // declared members, the targets replicate and save
    [OldName("HandleAnchorMinDrive")]
    public readonly FieldDrive<float2> HandleMinAnchor = new();
    [OldName("HandleAnchorMaxDrive")]
    public readonly FieldDrive<float2> HandleMaxAnchor = new();
    [OldName("FillAnchorMaxDrive")]
    public readonly FieldDrive<float2> FillMaxAnchor = new();

    // duplicable change action, see Button.Pressed
    public readonly SyncDelegate<Action<Slider, float>> ChangeAction;

    public event Action<Slider, float>? ValueChanged;

    // how far off the knob centre a press on the knob landed, the drag keeps it so the knob never jumps to the pointer
    private float _grab;

    public Slider()
    {
        Value = new Sync<float>(this, 0f);
        Min = new Sync<float>(this, 0f);
        Max = new Sync<float>(this, 1f);
        Power = new Sync<float>(this, 1f);
        HandleBias = new Sync<float2>(this, new float2(0f, 0.5f));
        Direction = new Sync<LayoutDirection>(this, LayoutDirection.Horizontal);
        ChangeAction = new SyncDelegate<Action<Slider, float>>(this);
    }

    public void SetAction(Action<Slider, float>? action)
    {
        if (action == null)
            return;
        if (action.Target is IWorldElement)
            ChangeAction.Target = action;
        else
            ValueChanged += action;
    }

    public override void OnStart()
    {
        base.OnStart();
        RebindVisuals();
    }

    public override void OnChanges()
    {
        base.OnChanges();
        UpdateHandleDrives();
    }

    // only for a slider built by hand or duplicated before a link was stored, UIBuilder links replicate and persist
    private void RebindVisuals()
    {
        if (Slot == null)
            return;

        // the maker sets the link, a receiver waits for it like any other value
        bool here = IsMintedHere;
        if (here && (HandleMinAnchor.ShouldApplyDefault || HandleMaxAnchor.ShouldApplyDefault))
        {
            var handle = Slot.FindChild("HandleArea", recursive: false)?.FindChild("Handle", recursive: false)?.GetComponent<RectTransform>();
            if (handle != null)
            {
                if (HandleMinAnchor.ShouldApplyDefault)
                    HandleMinAnchor.DriveTarget(handle.AnchorMin);
                if (HandleMaxAnchor.ShouldApplyDefault)
                    HandleMaxAnchor.DriveTarget(handle.AnchorMax);
            }
        }

        if (here && FillMaxAnchor.ShouldApplyDefault)
        {
            var fill = Slot.FindChild("Track", recursive: false)?.FindChild("Fill", recursive: false)?.GetComponent<RectTransform>();
            if (fill != null)
                FillMaxAnchor.DriveTarget(fill.AnchorMax);
        }

        UpdateHandleDrives();
    }

    // drags along the slider axis are the value, a clearly cross-axis drag goes to a scrolling ancestor so the slider
    // doesn't trap scrolls
    public override bool PassDragToParent(in float2 dragDelta)
        => Direction.Value == LayoutDirection.Vertical
            ? System.Math.Abs(dragDelta.x) > DragPassThreshold && System.Math.Abs(dragDelta.x) > System.Math.Abs(dragDelta.y)
            : System.Math.Abs(dragDelta.y) > DragPassThreshold && System.Math.Abs(dragDelta.y) > System.Math.Abs(dragDelta.x);

    // PointIn not LocalPoint, in a scrolled list the slider draws at its chunk offset and the raw canvas point
    // reads against the unscrolled rect and jumps the value -xlinka
    protected override void OnPress(in UIInteractionContext context)
    {
        var point = context.PointIn(Slot);
        _grab = 0f;
        if (KnobUnder(point, out float off))
        {
            _grab = off;
            return;
        }
        SetValueFromPoint(point);
    }

    protected override void OnDrag(in UIInteractionContext context)
    {
        SetValueFromPoint(context.PointIn(Slot));
    }

    // where the knob centre sits at the low end and how far it goes to the high end. a knob inside an inset area, like
    // the builder's HandleArea, travels less than the whole slider and a press mapped over the whole slider lands off
    // it, nudging the value on every grab. no knob = the slider's own rect -xlinka
    private bool Travel(out float start, out float length)
    {
        bool vertical = Direction.Value == LayoutDirection.Vertical;
        if (Knob() is { } knob && knob.Slot?.Parent?.GetComponent<RectTransform>() is { } area)
        {
            var box = area.ArrangedRect;
            length = vertical ? box.height : box.width;
            if (length > 0f)
            {
                float middle = vertical ? (knob.OffsetMin.Value.y + knob.OffsetMax.Value.y) * 0.5f : (knob.OffsetMin.Value.x + knob.OffsetMax.Value.x) * 0.5f;
                float bias = vertical ? HandleBias.Value.y : HandleBias.Value.x;
                start = (vertical ? box.yMin : box.xMin) + middle + bias * length;
                return true;
            }
        }
        start = 0f;
        length = 0f;
        var rect = RectTransform?.ArrangedRect;
        if (!rect.HasValue)
            return false;
        length = vertical ? rect.Value.height : rect.Value.width;
        start = vertical ? rect.Value.yMin : rect.Value.xMin;
        return length > 0f;
    }

    private RectTransform? Knob()
        => HandleMinAnchor.IsLinkValid && HandleMinAnchor.Field is SyncElement { Parent: RectTransform { IsDestroyed: false } knob } ? knob : null;

    // along the travel from the value, the knobs centre is worked out not read back so a layout a frame behind cant
    // skew it. across the travel the drawn box decides
    private bool KnobUnder(in float2 point, out float off)
    {
        off = 0f;
        if (Knob() is not { } knob || !Travel(out float start, out float length))
            return false;
        bool vertical = Direction.Value == LayoutDirection.Vertical;
        var box = knob.ArrangedRect;
        float half = (vertical ? box.height : box.width) * 0.5f;
        float along = (vertical ? point.y : point.x) - (start + ShownT() * length);
        bool across = vertical ? point.x >= box.xMin && point.x <= box.xMax : point.y >= box.yMin && point.y <= box.yMax;
        if (half <= 0f || !across || MathF.Abs(along) > half)
            return false;
        off = along;
        return true;
    }

    private void SetValueFromPoint(in float2 point)
    {
        if (!Travel(out float start, out float length)) return;
        bool vertical = Direction.Value == LayoutDirection.Vertical;
        float t = ((vertical ? point.y : point.x) - _grab - start) / length;
        if (t < 0f) t = 0f;
        if (t > 1f) t = 1f;
        if (Power.Value > 0f && Power.Value != 1f)
        {
            t = MathF.Pow(t, 1f / Power.Value);
        }

        float min = Min.Value;
        float max = Max.Value;
        float value = min + (max - min) * t;
        if (Value.Value == value) return;

        Value.Value = value;
        UpdateHandleDrives();
        ValueChanged?.Invoke(this, value);
        using (ForeignActionScope(this, ChangeAction.Target?.Target))
            ChangeAction.Target?.Invoke(this, value);
    }

    public void UpdateHandleDrives()
    {
        var anchor = GetHandleAnchor();
        if (HandleMinAnchor.IsLinkValid)
        {
            HandleMinAnchor.SetValue(anchor);
        }
        if (HandleMaxAnchor.IsLinkValid)
        {
            HandleMaxAnchor.SetValue(anchor);
        }
        if (FillMaxAnchor.IsLinkValid)
        {
            FillMaxAnchor.SetValue(Direction.Value == LayoutDirection.Vertical
                ? new float2(1f, anchor.y - HandleBias.Value.y)
                : new float2(anchor.x - HandleBias.Value.x, 1f));
        }
    }

    private float2 GetHandleAnchor()
    {
        float t = ShownT();
        return (Direction.Value == LayoutDirection.Vertical ? new float2(0f, t) : new float2(t, 0f)) + HandleBias.Value;
    }

    // share of the travel the knob is drawn at for the value
    private float ShownT()
    {
        float min = Min.Value;
        float max = Max.Value;
        float t = max != min ? (Value.Value - min) / (max - min) : 0f;
        if (t < 0f) t = 0f;
        if (t > 1f) t = 1f;

        float power = Power.Value;
        if (power > 0f && power != 1f)
        {
            t = MathF.Pow(t, power);
        }
        return t;
    }
}
