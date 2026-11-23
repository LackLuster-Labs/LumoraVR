// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components.Touch;

[ComponentCategory("Interaction/Touch")]
public class PlungerButton : TouchControl, ICustomInspectorUI
{
    // press direction in the parent's local space
    public readonly Sync<float3> PressAxis;

    // full travel in metres, rest to bottomed out
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Depth;

    // fraction of travel that trips the press
    public readonly Sync<float> PressThreshold;

    // fraction of travel to rise back above to release, keep it below PressThreshold
    public readonly Sync<float> ReleaseThreshold;

    // latches, no spring back. a second press clears it
    public readonly Sync<bool> Hold;

    // fraction of travel a latched button rests at so it looks held
    public readonly Sync<float> HoldDepthRatio;

    public readonly Sync<bool> IsPressed;

    public readonly Sync<bool> IsHovering;

    public readonly Sync<bool> IsHolding;

    // 0 at rest, 1 bottomed out
    public readonly Sync<float> CurrentDepth;

    // falls back to this slot when empty
    public readonly SyncRef<Slot> Plunger;

    // captured on attach
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> RestOffset;

    // driven as the caption, also used as the pointer label
    public readonly SyncRef<IField<string>> Label;

    public readonly SyncDelegate<TouchAction> Pressed;

    // every frame while held
    public readonly SyncDelegate<TouchAction> Pressing;

    public readonly SyncDelegate<TouchAction> Released;

    // slot RestOffset was measured against. a different slot re-measures, a save load must not
    // by then the drive left the slot pressed somewhere and re-measuring bakes that shit in as the new rest -xlinka
    [HideInInspector]
    private readonly SyncRef<Slot> _restSource;

    [HideInInspector]
    private readonly FieldDrive<float3> _plungerPosition;

    private TouchAction? _localPressed;
    private TouchAction? _localPressing;
    private TouchAction? _localReleased;

    private Slot? _boundPlunger;

    // this machines own touch past the press threshold, a toucher's copy of IsPressed that never syncs
    private bool _downHere;

    public PlungerButton()
    {
        PressAxis = new Sync<float3>(this, float3.Forward);
        Depth = new Sync<float>(this, 0.025f);
        PressThreshold = new Sync<float>(this, 0.85f);
        ReleaseThreshold = new Sync<float>(this, 0.55f);
        Hold = new Sync<bool>(this, false);
        HoldDepthRatio = new Sync<float>(this, 0.5f);
        IsPressed = new Sync<bool>(this, false);
        IsHovering = new Sync<bool>(this, false);
        IsHolding = new Sync<bool>(this, false);
        CurrentDepth = new Sync<float>(this, 0f);
        Plunger = new SyncRef<Slot>(this);
        RestOffset = new Sync<float3>(this, float3.Zero);
        Label = new SyncRef<IField<string>>(this);
        Pressed = new SyncDelegate<TouchAction>(this);
        Pressing = new SyncDelegate<TouchAction>(this);
        Released = new SyncDelegate<TouchAction>(this);
        _restSource = new SyncRef<Slot>(this);
        _plungerPosition = new FieldDrive<float3>(this) { LocalValueOnly = true };
    }

    public string? LabelText
    {
        get => Label.Target?.Value;
        set
        {
            if (Label.Target != null)
                Label.Target.Value = value!;
        }
    }

    public bool IsDownOrHeld => IsPressed.Value || IsHolding.Value;

    protected override string? PointerLabel => LabelText ?? base.PointerLabel;

    // a component method replicates, a closure stays local
    public void SetPressedAction(TouchAction? action) => Bind(Pressed, ref _localPressed, action);

    public void SetPressingAction(TouchAction? action) => Bind(Pressing, ref _localPressing, action);

    public void SetReleasedAction(TouchAction? action) => Bind(Released, ref _localReleased, action);

    public override SyncDelegate<TouchAction>? ResponseSlot(TouchResponse response) => response switch
    {
        TouchResponse.Pressed => Pressed,
        TouchResponse.Pressing => Pressing,
        TouchResponse.Released => Released,
        _ => null,
    };

    public override void OnAttach()
    {
        base.OnAttach();
        CaptureRestOffset();
    }

    public override void OnStart()
    {
        base.OnStart();
        Plunger.OnTargetChange += _ => EnsureDrive();
        EnsureDrive();
        ApplyVisual();
    }

    public override void OnChanges()
    {
        base.OnChanges();
        EnsureDrive();
        ApplyVisual();
    }

    public override void OnDestroy()
    {
        _plungerPosition.DriveTarget(null);
        base.OnDestroy();
    }

    // run after moving the visual by hand or the button springs back to the old rest
    [SyncMethod]
    public void CaptureRestOffset()
    {
        var target = ResolvePlunger();
        if (target == null)
            return;

        RestOffset.Value = target.LocalPosition.Value;
        _restSource.Target = target;
    }

    public void BuildInspectorBody(UIBuilder ui)
    {
        InspectorStats.AddRow(ui, TouchLocale.Travel, TouchLocale.TravelValue(Clamp01(CurrentDepth.Value) * 100f, Depth.Value * 100f));
        InspectorStats.AddRow(ui, TouchLocale.Thresholds, TouchLocale.ThresholdsValue(Clamp01(PressThreshold.Value) * 100f, Clamp01(ReleaseThreshold.Value) * 100f));
        InspectorStats.AddRow(ui, TouchLocale.State, IsPressed.Value ? TouchLocale.Pressed
            : IsHolding.Value ? TouchLocale.Latched : IsHovering.Value ? TouchLocale.Hovered : TouchLocale.Idle);

        var plunger = ResolvePlunger();
        InspectorStats.AddRow(ui, TouchLocale.Drive, _plungerPosition.Target == null
            ? TouchLocale.NotBound
            : TouchLocale.Driving(plunger?.SlotName.Value ?? "?"));

        float3 rest = RestOffset.Value;
        InspectorStats.AddRow(ui, TouchLocale.Rest, $"{rest.x:0.###}, {rest.y:0.###}, {rest.z:0.###}");

        if (Clamp01(ReleaseThreshold.Value) >= Clamp01(PressThreshold.Value))
            InspectorStats.AddRow(ui, TouchLocale.Warning, TouchLocale.Chatter);
    }

    protected override void OnTouchContact(in TouchContact contact)
    {
        if (contact.Hover == TouchPhase.Begin)
        {
            IsHovering.Value = true;
            PulseHover(in contact);
        }
        else if (contact.Hover == TouchPhase.End)
        {
            IsHovering.Value = false;
        }

        if (contact.Contact == TouchPhase.End || contact.Contact == TouchPhase.None)
        {
            if (contact.Contact == TouchPhase.End)
                ClearPress(in contact);
            return;
        }

        float travel = contact.Kind == TouchProbeKind.Remote
            ? 1f
            : MeasureTravel(in contact);

        CurrentDepth.Value = travel;

        float press = Clamp01(PressThreshold.Value);
        float release = Clamp01(ReleaseThreshold.Value);

        if (!IsPressed.Value)
        {
            if (travel >= press)
                RunPress(in contact);
        }
        else if (travel <= release)
        {
            RunRelease(in contact);
        }
        else
        {
            Run(Pressing, _localPressing, in contact);
        }
    }

    // travel is measured from the tip, not the surface point. the surface point stops at the collider face and pegs
    // travel at zero -xlinka
    private float MeasureTravel(in TouchContact contact)
    {
        var target = ResolvePlunger();
        var frame = target?.Parent ?? target;
        if (frame == null)
            return 0f;

        float3 axis = PressAxis.Value.Normalized;
        if (axis.LengthSquared < 1e-8f)
            axis = float3.Forward;

        float depth = MathF.Max(Depth.Value, 1e-4f);
        float3 local = frame.GlobalPointToLocal(contact.Tip) - RestOffset.Value;
        return Clamp01(float3.Dot(axis, local) / depth);
    }

    // same thresholds the authority presses on, from the toucher's own tip, or a finger resting on the cap would count
    protected override bool PressesHere(in TouchContact contact)
    {
        if (contact.Contact != TouchPhase.Begin && contact.Contact != TouchPhase.Stay)
        {
            _downHere = false;
            return false;
        }
        float travel = contact.Kind == TouchProbeKind.Remote ? 1f : MeasureTravel(in contact);
        if (!_downHere && travel >= Clamp01(PressThreshold.Value))
        {
            _downHere = true;
            return true;
        }
        if (_downHere && travel <= Clamp01(ReleaseThreshold.Value))
            _downHere = false;
        return false;
    }

    private void RunPress(in TouchContact contact)
    {
        IsPressed.Value = true;

        // the next press on a latched button unlatches it, so check the latch before setting it or the same press
        // re-arms it -xlinka
        if (IsHolding.Value)
            IsHolding.Value = false;
        else if (Hold.Value)
            IsHolding.Value = true;

        PulseContact(in contact);
        Run(Pressed, _localPressed, in contact);
    }

    private void RunRelease(in TouchContact contact)
    {
        IsPressed.Value = false;
        PulseContact(in contact);
        Run(Released, _localReleased, in contact);
    }

    private void ClearPress(in TouchContact contact)
    {
        CurrentDepth.Value = 0f;
        if (IsPressed.Value)
            RunRelease(in contact);
    }

    private Slot? ResolvePlunger()
    {
        var target = Plunger.Target;
        if (target != null && !target.IsDestroyed)
            return target;
        return Slot != null && !Slot.IsDestroyed ? Slot : null;
    }

    private void EnsureDrive()
    {
        var target = ResolvePlunger();
        if (ReferenceEquals(target, _boundPlunger) && _plungerPosition.Target != null)
            return;
        // drive and rest replicate, only a machine that may write them does this
        if (!_plungerPosition.IsWriteAllowedQuietly())
            return;

        _plungerPosition.DriveTarget(null);
        _boundPlunger = target;
        if (target == null)
            return;

        if (_restSource.Target != target)
            CaptureRestOffset();

        _plungerPosition.DriveTarget(target.LocalPosition);
    }

    private void ApplyVisual()
    {
        if (_plungerPosition.Target == null)
            return;

        float3 axis = PressAxis.Value.Normalized;
        if (axis.LengthSquared < 1e-8f)
            axis = float3.Forward;

        float resting = IsHolding.Value ? Clamp01(HoldDepthRatio.Value) : 0f;
        float travel = MathF.Max(Clamp01(CurrentDepth.Value), resting);

        _plungerPosition.SetValue(RestOffset.Value + axis * (Depth.Value * travel));
    }

    private static float Clamp01(float value)
        => value < 0f ? 0f : (value > 1f ? 1f : value);
}
