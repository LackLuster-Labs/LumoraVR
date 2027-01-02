// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Lumora.Core.Components.UI;
using Lumora.Core.Input;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Interaction;

[ComponentCategory("Interaction")]
[DefaultUpdateOrder(-1000)]
[UserspaceOnly]
public sealed class UserspacePointer : Component
{
    public readonly Sync<Chirality> Side = new();

    // closer than this on a grab sits inside the hand
    private const float MinHoldDistance = 0.1f;

    // metres, longest side. a panel already outside is never pulled in by the grab, only kept from going further -xlinka
    private const float MinCarriedSize = 0.15f;
    private const float MaxCarriedSize = 4f;

    // how far past a carried widget the beam still finds the dash. the widget follows the curved surface, so this
    // only covers one frame of the surface moving away
    private const float WidgetSurfaceReach = 0.1f;

    // lengths above are at the users own scale, in a headset userspace is at their size
    // in world metres a small users hold sits out past the dash and swings about a point behind it -xlinka
    private static float AtTheirSize(float metres) => metres * PanelPlacement.UserspaceScale();

    private static readonly UserspacePointer?[] _bySide = new UserspacePointer?[2];

    private Slot? _laserSlot;
    private InteractionBeam? _laser;
    private Grabber? _grabber;
    private bool _prevGrabHeld;
    private bool _laserHold;
    private float _holdDistance;
    private bool _freePanelCarry;

    private const float WheelSlideStep = 0.12f;
    private const float WheelResizeStep = 0.10f;
    private float _twist;
    private float _originalTwist;
    private bool _freeRotation;
    private double _lastAlignPress = -1000.0;
    private bool _prevPrimaryHeld;
    private bool _primaryOff;
    private bool _carryStickHeld;
    private bool _alignOnClick;
    private readonly LaserCarry.Straightener _straightener = new();
    private UserInputState? _wheelCapturedOn;

    public static UserspacePointer? ForSide(Chirality side)
    {
        var pointer = _bySide[SideIndex(side)];
        return pointer != null && !pointer.IsDestroyed ? pointer : null;
    }

    private static int SideIndex(Chirality side) => side == Chirality.Left ? 0 : 1;

    public WidgetPanel? HeldPanel
    {
        get
        {
            if (_grabber == null)
                return null;
            var held = _grabber.GrabbedObjects;
            for (int i = 0; i < held.Count; i++)
            {
                var panel = WidgetPanel.From(held[i]);
                if (panel != null)
                    return panel;
            }
            return null;
        }
    }

    public override void OnInit()
    {
        base.OnInit();
        Side.Value = Chirality.Right;
    }

    public override void OnStart()
    {
        base.OnStart();
        _carryInput = Engine.Current?.InputInterface?.Actions;
        if (_carryInput != null) _carryInput.BeforeEvaluate += CaptureCarryInput;

        // child slot not this one, the beam has to leave from the world hands point at the tool holder and this slot
        // is the tracked controller -xlinka
        // middleman touched this -lillypk
        var laserParent = Slot.FindChild("OffsetMiddleMan", recursive: false) ?? Slot;
        _laserSlot = laserParent.FindChild("Laser", recursive: false)
            ?? Slot.FindChild("Laser", recursive: false) ?? laserParent.AddSlot("Laser");
        _laser = _laserSlot.GetComponent<InteractionBeam>() ?? _laserSlot.AttachComponent<InteractionBeam>();
        _laser.ControllerSide.Value = Side.Value;
        _laser.SetRole(InteractionBeam.Role.Userspace);
        _laser.SetIgnoreRoot(Slot);        // never let the pointer trip over its own rig, held items included
        // VR draws the beam hand to panel off the world beam's tip, desktop is cursor only like the world laser
        _laser.ShowDesktopBeam.Value = false;
        _laser.SetDormant(true);           // parked until the dash opens
        _grabber = Slot.GetComponent<Grabber>() ?? Slot.AttachComponent<Grabber>();
        _bySide[SideIndex(Side.Value)] = this;
    }

    // world hand lifted above the dash while a panel is up. per side so a hand not pointing at userspace still shows
    // over the dash
    private readonly UserspaceHandOverlay _handOverlay = new();

    public UserspaceHandOverlay HandOverlay => _handOverlay;

    public bool OwnsHand { get; private set; }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (_laser == null) return;

        var input = Engine.Current?.InputInterface;
        FollowWorldTip();
        bool wantsPointer = input != null
            && (input.IsDashboardOpen || (input.IsVRActive && VrKeyboard.LocalShown));
        bool vr = input?.IsVRActive == true;
        // always casting so a panel left up in userspace (camera's, a widget carried off the dash) works with the
        // dash closed
        // only takes the hand while on something, or with the dash open on desktop where the dash has the one pointer
        // -xlinka
        // the hand the simple menu rides points at nothing but the keyboard, what it carries stays on its beam
        bool carriesMenu = vr && input!.MenuHand == Side.Value;
        bool keyboardOnly = carriesMenu && !_laserHold;
        bool live = input != null && (vr || Side.Value == Chirality.Right) && (!keyboardOnly || VrKeyboard.LocalShown);
        _laser.ClaimsDesktop = !vr && wantsPointer;

        // while something else owns the triggers only a dash or keyboard brought up meanwhile takes them
        // held off till trigger release so the captured pull never lands as a press -xlinka
        bool captured = vr && !wantsPointer && UserInputState.ForFocusedLocalUser?.TriggerCaptured == true;
        bool primaryRaw = input != null && ReadPrimary(input);
        if (captured)
            _primaryOff = true;
        else if (!primaryRaw)
            _primaryOff = false;
        bool primaryHeld = primaryRaw && !_primaryOff && !(carriesMenu && (_laserHold || !VrKeyboard.LocalShown));
        bool primaryPressed = primaryHeld && !_prevPrimaryHeld;
        _prevPrimaryHeld = primaryHeld;
        HoldStick();
        // wheel goes to the carried item, widgets lifted off the dash included
        CaptureWheel(live && !vr && _laserHold);

        // feed state BEFORE the laser casts so it sees this frame's press and userspace as its only target -xlinka
        _laser.SetDormant(!live || (captured && !_laserHold));
        if (live)
        {
            // whole userspace subtree, keyboard is a sibling of the dash, restricting to one makes the other
            // unclickable -xlinka
            _laser.SetExclusiveRoot(keyboardOnly ? VrKeyboard.LocalInstance?.Slot
                : Templates.Userspace.LocalRoot ?? UserspaceDashboard.LocalInstance?.SurfaceSlot);
            // carrying on the beam the trigger doesnt press the panel under it, same as the world hand tool, or
            // moving the keyboard types on it -xlinka
            _laser.SetToolState(primaryHeld && !_laserHold, _laserHold);
            // before the distance push so the beam ends where the holder lands this frame
            if (_laserHold)
                ApplyCarryInputs(input!, vr, delta, primaryPressed);
            _laser.SetHoldDistance(_laserHold ? _holdDistance : null, _laserHold && HeldPanel != null ? AtTheirSize(WidgetSurfaceReach) : 0f);
        }

        // cast here, this hands world laser reads the verdict right after and a stale one lets a press land a frame
        // late
        // laser update is frame-guarded so this stays the one cast -xlinka
        _laser.RefreshNow(delta);

        bool active = live && ((!vr && wantsPointer) || _laser.IsActive || _laserHold);
        OwnsHand = active;
        if (input != null)
        {
            float hitDistance = float.PositiveInfinity;
            if (active && _laserHold)
                hitDistance = _holdDistance;
            else if (active && _laser.IsActive)
                hitDistance = _laser.CurrentHitDistance;
            input.SetUserspaceLaserActive(Side.Value, active, live && _laser.RawHitFound);
            input.SetUserspaceLaserHit(Side.Value, hitDistance);
        }

        bool liftHand = vr && (wantsPointer || active || CameraPanel.IsOpen);
        _handOverlay.Sync(liftHand ? Engine.Current?.WorldManager?.FocusedWorld?.LocalUser?.Root : null, Side.Value, liftHand);

        UpdateGrab(input, active);
    }

    private void FollowWorldTip()
    {
        if (_laserSlot == null || _laserSlot.IsDestroyed)
            return;
        HandTool.TryGetPublishedTipPose(Side.Value, out var position, out var rotation);
        if (float3.Distance(_laserSlot.LocalPosition.Value, position) > 1e-5f)
            _laserSlot.LocalPosition.Value = position;
        if (MathF.Abs(floatQ.Dot(_laserSlot.LocalRotation.Value, rotation)) < 1f - 1e-5f)
            _laserSlot.LocalRotation.Value = rotation;
    }

    public override void OnLateUpdate(float delta)
    {
        base.OnLateUpdate(delta);
        if (!_laserHold || _laser == null || _grabber == null)
            return;
        // a hand stretching the other hand's load rides its beam too, the gap between the two holders sets the load's
        // size
        if (!_grabber.IsHoldingObjects && !_grabber.IsScaling)
        {
            _laserHold = false;
            _laser.SetHoldDistance(null);
            return;
        }
        if (!_freePanelCarry && HeldPanel != null && UserspaceDashboard.LocalInstance?.SurfaceSlot?.GetComponent<DashSurfacePortal>() is { } portal
            && portal.TryTouchProject(_laser.RayOrigin, _laser.RayDirection, float.PositiveInfinity, out var onDash))
            _holdDistance = MathF.Max(AtTheirSize(MinHoldDistance), onDash.Distance);
        PlaceHolder(!_freePanelCarry && CarriesPanel());
        // right after the holder lands, late updates run in the order things were made, not by update order
        if (!_freeRotation)
            UserspaceDashboard.LocalInstance?.LeanWhileCarried(_grabber, delta);
    }

    private void PlaceHolder(bool facesDash)
    {
        var holder = _grabber?.HolderSlot;
        if (holder == null || _laser == null)
            return;
        holder.GlobalPosition = _laser.RayOrigin + _laser.RayDirection * _holdDistance;
        holder.GlobalRotation = HoldRotation(facesDash);
    }

    private void UpdateGrab(InputInterface? input, bool active)
    {
        if (_grabber == null || _laser == null)
            return;

        // grip edge only like the world hand, a grip already closed when the beam lands takes nothing till reopened
        // so sweeping a squeezed hand never picks things up -xlinka
        bool held = input?.Actions?.Interaction(Side.Value).Grab.Held == true;
        if (held && !_prevGrabHeld)
        {
            if (active)
                BeginGrab();
        }
        else if (!held && _prevGrabHeld)
            EndGrab();
        if (!active && (_grabber.IsHoldingObjects || _grabber.IsScaling))
            EndGrab();
        _prevGrabHeld = held;
    }

    private void BeginGrab()
    {
        IGrabbable? grabbable = null;
        if (_laser!.CurrentPointerTarget is DashSurfacePortal portal)
            grabbable = portal.TryGrab(_laser);
        grabbable ??= FindGrabbable(_laser.CurrentHitSlot ?? (_laser.CurrentTarget as Component)?.Slot);
        if (grabbable == null)
            return;

        // park the holder on the hit point before taking the item so it keeps its offset from the grab point. stretch
        // measures from here too
        _holdDistance = MathF.Max(AtTheirSize(MinHoldDistance), _laser.CurrentHitDistance);
        _freePanelCarry = false;
        ResetCarryTurn();
        PlaceHolder(!NoDeskUp && WidgetPanel.From(grabbable) != null);
        if (!_grabber!.TryGrab(grabbable))
            return;
        _laserHold = true;
        if (_grabber.IsScaling)
            LimitStretch();
    }

    private void EndGrab()
    {
        // the hand has moved this frame and the late write never comes, the load would leave with the hands whole
        // turn -xlinka
        if (_laserHold)
            PlaceHolder(!_freePanelCarry && CarriesPanel());
        // before the release, once the carrying hand lets go the stretching hands reference is dead
        var heir = StretchingHand();
        var load = heir != null ? new List<IGrabbable>(_grabber!.GrabbedObjects) : null;
        if (_grabber!.IsHoldingObjects && _laser!.CurrentPointerTarget is DashSurfacePortal portal)
        {
            // a copy, a grid that takes an item releases it from this grabber mid-walk
            var items = new List<IGrabbable>(_grabber.GrabbedObjects);
            portal.TryReceive(items, _laser);
        }
        _grabber.ReleaseAll();
        _laserHold = false;
        _laser!.SetHoldDistance(null);
        // what the dash didn't take stays in the other hand at the stretched size
        if (heir != null && load != null)
            heir.CarryOn(load, _freePanelCarry);
    }

    private UserspacePointer? StretchingHand()
    {
        var other = ForSide(Side.Value == Chirality.Left ? Chirality.Right : Chirality.Left);
        return other?._grabber != null && _grabber != null && ReferenceEquals(other._grabber.ScaleReference, _grabber)
            ? other
            : null;
    }

    // carrying hand let go mid-stretch, this hand takes the load on its own beam, same pose and size, as a plain
    // one-hand carry
    private void CarryOn(List<IGrabbable> load, bool freePanelCarry)
    {
        if (_grabber == null || _laser == null)
            return;
        _freePanelCarry = freePanelCarry;
        bool facesDash = !_freePanelCarry && CarriesPanel();
        _grabber.EndScaleReference();
        ResetCarryTurn();
        PlaceHolder(facesDash);
        bool carrying = false;
        foreach (var item in load)
        {
            if (item is Component { IsDestroyed: false } && !item.IsGrabbed && _grabber.TryGrab(item))
                carrying = true;
        }
        _laserHold = carrying;
        _laser.SetHoldDistance(carrying ? _holdDistance : null);
    }

    // size bounds as stretch limits, from the load's size when the grip closes
    private void LimitStretch()
    {
        var partner = _grabber?.ScaleReference;
        if (partner == null || !LoadScaleRange(partner.GrabbedObjects, out float shrink, out float grow))
            return;
        _grabber!.LimitScaleFactor(shrink, grow);
    }

    // longest panel side in metres over what it draws and every canvas face under it, boxed in panel space so tilt
    // doesn't change it
    // a panel showing a canvas rendered elsewhere measures the surface it shows it on. 0 when there's nothing to
    // measure
    private static float PanelSize(Slot? slot)
    {
        if (slot == null || slot.IsDestroyed)
            return 0f;
        var box = new BoundingBox();
        box.MakeEmpty();
        if (SlotBoundsHelper.TryComputeLocalBounds(slot, out var drawn))
            box.Encapsulate(drawn);
        foreach (var canvas in slot.GetComponentsInChildren<Canvas>())
        {
            if (canvas.IsDestroyed || canvas.Slot == null || !canvas.Slot.IsActive)
                continue;
            var rect = canvas.RootRectTransform ?? canvas.Slot.GetComponent<RectTransform>();
            if (rect == null)
                continue;
            var face = rect.ArrangedRect;
            if (face.IsEmpty)
                continue;
            for (int corner = 0; corner < 4; corner++)
            {
                var local = new float3((corner & 1) == 0 ? face.xMin : face.xMax, (corner & 2) == 0 ? face.yMin : face.yMax, 0f) * canvas.SlotPerUnit;
                box.Encapsulate(slot.GlobalPointToLocal(canvas.Slot.LocalPointToGlobal(local)));
            }
        }
        if (box.IsEmpty)
            return 0f;
        var size = box.Size;
        var scale = slot.GlobalScale;
        float unit = MathF.Max(MathF.Abs(scale.x), MathF.Max(MathF.Abs(scale.y), MathF.Abs(scale.z)));
        return MathF.Max(size.x, MathF.Max(size.y, size.z)) * unit;
    }

    // resize range from the current size as factors either side of 1. the dash keeps its own sizes, anything else
    // stays between readable and not swallowing the view
    // both in the user's metres. false with nothing to measure -xlinka
    private static bool LoadScaleRange(IReadOnlyList<IGrabbable> load, out float shrink, out float grow)
    {
        shrink = 0f;
        grow = float.PositiveInfinity;
        float person = PanelPlacement.UserspaceScale();
        bool measured = false;
        for (int i = 0; i < load.Count; i++)
        {
            var slot = (load[i] as Component)?.Slot;
            if (slot == null || slot.IsDestroyed)
                continue;
            var stand = QuickStand.LocalInstance;
            bool menu = stand != null && ReferenceEquals(stand.PanelSlot, slot);
            if (menu || slot.GetComponent<UserspaceDashboard>() != null)
            {
                float now = MathF.Abs(slot.GlobalScale.y) / person;
                if (!float.IsFinite(now) || now <= 0f)
                    continue;
                var range = !menu ? SettingsCatalog.DashSize : stand!.Surface?.Bend > 0f ? SettingsCatalog.MenuSize : SettingsCatalog.SmallMenuSize;
                shrink = MathF.Max(shrink, range.Min / now);
                grow = MathF.Min(grow, range.Max / now);
                measured = true;
                continue;
            }
            float size = PanelSize(slot);
            if (size <= 0f)
                continue;
            shrink = MathF.Max(shrink, MinCarriedSize * person / size);
            grow = MathF.Min(grow, MaxCarriedSize * person / size);
            measured = true;
        }
        shrink = MathF.Min(1f, shrink);
        grow = MathF.Max(1f, grow);
        return measured;
    }

    // true for a widget panel load, this hand's own or the one it's stretching, so a hand that takes over the carry
    // holds it the same way
    // nothing to lay a widget on while the simple menu stands on a panel of its own, so it is carried like anything else
    private static bool NoDeskUp => UserspaceDashboard.LocalInstance is { OnStand: true };

    private bool CarriesPanel()
    {
        if (NoDeskUp)
            return false;
        if (HeldPanel != null)
            return true;
        var partner = _grabber?.ScaleReference;
        if (partner == null)
            return false;
        var load = partner.GrabbedObjects;
        for (int i = 0; i < load.Count; i++)
        {
            if (WidgetPanel.From(load[i]) != null)
                return true;
        }
        return false;
    }

    private floatQ HoldRotation(bool facesDash)
    {
        if (facesDash)
            return UserspaceDashboard.LocalInstance?.SurfaceSlot?.GlobalRotation ?? Slot.GlobalRotation;
        if (_freeRotation || _laser == null || !TryUserFrame(out var head, out var headRotation, out var rootUp))
            return Slot.GlobalRotation;
        float angle = _twist;
        if (Engine.Current?.InputInterface?.IsVRActive == true)
            angle += LaserCarry.DeltaAngle(_originalTwist, CurrentTwist(rootUp)) * 0.5f;
        float3 holderPosition = _laser.RayOrigin + _laser.RayDirection * _holdDistance;
        return LaserCarry.UprightRotation(HandTool.BeamRotationMode.AxisY, rootUp, head, holderPosition, _laser.RayDirection,
            headRotation * float3.Right, headRotation * float3.Backward, angle);
    }

    // userspace has no user root, the focused world's local user shares its coordinates so the carry is upright in
    // that user's frame
    private static bool TryUserFrame(out float3 headPosition, out floatQ headRotation, out float3 rootUp)
    {
        var root = Engine.Current?.WorldManager?.FocusedWorld?.LocalUser?.Root;
        if (root == null || root.IsDestroyed || root.Slot == null)
        {
            headPosition = default;
            headRotation = floatQ.Identity;
            rootUp = float3.Up;
            return false;
        }
        headPosition = root.HeadPosition;
        headRotation = root.HeadRotation;
        rootUp = root.Slot.Up;
        return true;
    }

    private float CurrentTwist(float3 rootUp)
    {
        if (_laser == null || _laserSlot == null || _laserSlot.IsDestroyed)
            return 0f;
        return LaserCarry.TwistAngle(rootUp, -_laserSlot.Forward, _laserSlot.Up);
    }

    // new carry = upright, untwisted, wrist roll at the grab is zero
    private void ResetCarryTurn()
    {
        _twist = 0f;
        _freeRotation = false;
        _alignOnClick = false;
        _straightener.Clear();
        _lastAlignPress = -1000.0;
        _originalTwist = TryUserFrame(out _, out _, out var rootUp) ? CurrentTwist(rootUp) : 0f;
    }

    private void ApplyCarryInputs(InputInterface input, bool vr, float delta, bool primaryPressed)
    {
        if (_grabber == null || _laser == null)
            return;
        var hand = input.Actions?.Interaction(Side.Value);
        if (hand == null)
            return;

        _straightener.Step(_grabber.HolderSlot, delta);

        if (!_freePanelCarry && CarriesPanel())
        {
            // keep the grid placement until the user actually adjusts the item
            // otherwise the late dash projection overwrites every push/pull on the next frame
            bool adjusting = hand.HoldAxis.Value != float2.Zero || !vr && hand.HoldScroll.Value != 0f;
            if (!adjusting)
                return;
            _freePanelCarry = true;
            KeepLoadInPlace(() => PlaceHolder(false));
        }

        bool canScale = _grabber.CanScaleHeldObjects;
        float scaleStep;
        // push/pull in the users own metres, in world metres a small users stick sends the dash off at tens of their
        // metres a second -xlinka
        float person = PanelPlacement.UserspaceScale();
        float reach = _holdDistance / person;
        if (vr)
            LaserCarry.ApplyVrAxis(hand, delta, canScale, ref reach, ref _twist, out scaleStep);
        else
        {
            LaserCarry.ApplyWheel(hand, WheelSlideStep, WheelResizeStep, canScale, ref reach, out scaleStep);
            // desktop pad d-pad pushes, pulls and resizes at the headset stick's pace, not a notch a frame
            if (hand.HoldAxis.Value != float2.Zero)
            {
                LaserCarry.ApplyVrAxis(hand, delta, canScale, ref reach, ref _twist, out float padStep);
                scaleStep += padStep;
            }
        }
        float nearest = AtTheirSize(MinHoldDistance);
        _holdDistance = System.Math.Clamp(reach * person, nearest, MathF.Max(_laser.MaxDistance.Value, nearest));
        if (scaleStep != 0f)
            ResizeLoad(scaleStep);
        if (primaryPressed)
        {
            if (LaserCarry.AlignWaitsForClick(input, Side.Value))
                _alignOnClick = true;
            else
                AlignPress();
        }
        if (_alignOnClick && !hand.Primary.Held)
        {
            _alignOnClick = false;
        }
        else if (_alignOnClick && hand.Primary.DeepHeld)
        {
            _alignOnClick = false;
            AlignPress();
        }
    }

    // same size limits as the two-beam stretch
    private void ResizeLoad(float scaleStep)
    {
        var holder = _grabber?.HolderSlot;
        if (holder == null)
            return;
        float factor = LaserCarry.ScaleFactor(scaleStep);
        if (LoadScaleRange(_grabber!.GrabbedObjects, out float shrink, out float grow))
            factor = System.Math.Clamp(factor, shrink, grow);
        if (factor != 1f)
            holder.GlobalScale = holder.GlobalScale * factor;
    }

    // one press straightens, a second inside the window toggles upright/free and straightens again
    private void AlignPress()
    {
        double now = World?.TotalTime ?? 0.0;
        if (now - _lastAlignPress < LaserCarry.DoublePressWindow)
        {
            _straightener.Clear();
            _freeRotation = !_freeRotation;
            KeepLoadInPlace(() => PlaceHolder(false));
            _lastAlignPress = -1000.0;
        }
        else
        {
            _lastAlignPress = now;
        }
        StraightenLoad();
    }

    // re-frames the holder under the load without moving the load
    private void KeepLoadInPlace(Action action)
    {
        if (_grabber == null)
            return;
        var slots = new List<Slot>();
        var poses = new List<(float3 Position, floatQ Rotation)>();
        foreach (var item in _grabber.GrabbedObjects)
        {
            if (item is Component { Slot: { IsRemoved: false } slot })
            {
                slots.Add(slot);
                poses.Add((slot.GlobalPosition, slot.GlobalRotation));
            }
        }
        action();
        for (int i = 0; i < slots.Count; i++)
        {
            if (slots[i].IsRemoved)
                continue;
            slots[i].GlobalPosition = poses[i].Position;
            slots[i].GlobalRotation = poses[i].Rotation;
        }
    }

    // desktop, a panel (canvas on its own slot, or a popped-out window with the surface on a child) faces the eye
    // upright on the users up
    // anything else gets its nearest axis put on the users up
    private void StraightenLoad()
    {
        if (_grabber == null || !TryUserFrame(out var head, out var headRotation, out var rootUp))
            return;
        // holder rode the hand since the late pass, put it where the late pass will or the straighten keeps the wobble
        PlaceHolder(!_freePanelCarry && CarriesPanel());
        bool vr = Engine.Current?.InputInterface?.IsVRActive == true;
        foreach (var item in _grabber.GrabbedObjects)
        {
            if (item is not Component { Slot: { IsRemoved: false } slot })
                continue;
            bool face = !vr && (slot.GetComponent<Canvas>() != null || slot.GetComponent<RectTransform>() != null
                || slot.GetComponent<DashWindowPanel>() != null);
            if (face && LaserCarry.TryFaceRotation(head, headRotation * float3.Backward, rootUp, slot.GlobalPosition, out var facing))
                slot.GlobalRotation = facing;
            else
                _straightener.Begin(slot, rootUp);
        }
    }

    // remembers which input state it captured on so a world switch mid-carry releases the right one
    private void CaptureWheel(bool active)
    {
        if (active == (_wheelCapturedOn != null))
            return;
        if (active)
        {
            _wheelCapturedOn = UserInputState.ForFocusedLocalUser;
            _wheelCapturedOn?.SetScrollWheelCaptured(this, true);
        }
        else
        {
            _wheelCapturedOn!.SetScrollWheelCaptured(this, false);
            _wheelCapturedOn = null;
        }
    }

    private IGrabbable? FindGrabbable(Slot? start)
    {
        for (var s = start; s != null; s = s.Parent)
        {
            var grabbable = s.GetComponent<Grabbable>();
            // the other hand's load isn't grabbable but gripping it starts the stretch
            if (grabbable != null && (grabbable.CanGrab(_grabber!) || _grabber!.IsScaleCandidate(grabbable)))
                return grabbable;
        }
        return null;
    }

    private bool ReadPrimary(InputInterface input)
    {
        return input.Actions?.Interaction(Side.Value).Primary.Held == true;
    }

    public override void OnDestroy()
    {
        if (_carryInput != null) _carryInput.BeforeEvaluate -= CaptureCarryInput;
        _carryInput = null;
        int index = SideIndex(Side.Value);
        if (ReferenceEquals(_bySide[index], this))
            _bySide[index] = null;
        _handOverlay.RestoreAll();
        CaptureWheel(false);
        var input = Engine.Current?.InputInterface;
        input?.SetUserspaceLaserActive(Side.Value, false, false);
        input?.SetUserspaceLaserHit(Side.Value, float.PositiveInfinity);
        base.OnDestroy();
    }

    private Input.Actions.InputBindingMap? _carryInput;

    private void CaptureCarryInput()
    {
        if (IsDestroyed || !IsExecutionAllowed || !Enabled.Value || !Slot.IsActive
            || Engine.Current?.InputInterface?.IsVRActive != true) return;
        HoldStick();
    }

    // a load takes the stick and its click. a list on the simple menu or the dash takes the stick too, walking off or
    // turning while reading down a page is shit - xlinka
    private void HoldStick()
    {
        var input = Engine.Current?.InputInterface;
        bool vr = input?.IsVRActive == true;
        bool scrolls = vr && !_laserHold && _laser != null
            && (QuickStand.LocalInstance?.ScrollsUnder(_laser) == true || UserspaceDashboard.LocalInstance?.ScrollsUnder(_laser) == true);
        _scrolled = scrolls || _scrolled && _carryStickHeld && !_laserHold;
        LaserCarry.HoldStickWhile(input?.Actions?.Interaction(Side.Value), vr && (_laserHold || scrolls), ref _carryStickHeld, click: !_scrolled);
    }

    private bool _scrolled;
}
