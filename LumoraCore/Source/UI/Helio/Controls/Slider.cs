// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI.Layout;
using Lumora.Core;
using Lumora.Core.Math;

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

    protected override void OnPress(in UIInteractionContext context)
    {
        SetValueFromPoint(in context);
    }

    protected override void OnDrag(in UIInteractionContext context)
    {
        SetValueFromPoint(in context);
    }

    private void SetValueFromPoint(in UIInteractionContext context)
    {
        var rect = RectTransform?.ArrangedRect;
        bool vertical = Direction.Value == LayoutDirection.Vertical;
        if (!rect.HasValue || (vertical ? rect.Value.height : rect.Value.width) <= 0f) return;

        // PointIn not LocalPoint, in a scrolled list the slider draws at its chunk offset and the raw canvas point
        // reads against the unscrolled rect and jumps the value -xlinka
        var point = context.PointIn(Slot);
        float t = vertical
            ? (point.y - rect.Value.yMin) / rect.Value.height
            : (point.x - rect.Value.xMin) / rect.Value.width;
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

        return (Direction.Value == LayoutDirection.Vertical ? new float2(0f, t) : new float2(t, 0f)) + HandleBias.Value;
    }
}
