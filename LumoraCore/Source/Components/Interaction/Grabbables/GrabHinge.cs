// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Touch;
using Lumora.Core.Input;
using Lumora.Core.Math;
using Lumora.Warden;
using Lumora.Script;

namespace Lumora.Core.Components.Interaction;

// turn runs on the holders machine and replicates, the gate lets the holder write this slots rotation only
// spring back runs on every machine from the released rotation, authority writes the landing, no holder left -xlinka
[ComponentCategory("Interaction/Grabbables")]
[SingleInstancePerSlot]
public sealed class GrabHinge : Component, IGrabbable, ISlotGrabSurface, IGrabHolderSurface
{
    public readonly Sync<bool> AllowGrab;
    [OldName("AllowSteal")]
    public readonly Sync<bool> AllowSnatch;
    [OldName("AllowOnlyPhysicalGrab")]
    public readonly Sync<bool> HandGrabOnly;
    public readonly Sync<int> GrabPriority;
    [OldName("DropOnDisable")]
    public readonly Sync<bool> ReleaseOnDisable;

    [OldName("EditModeOnly")]
    public readonly Sync<bool> BuildersOnly;
    public readonly Sync<GrabUserFilter> UserFilter;

    public readonly Sync<float3> Axis;
    public readonly Sync<float3> TwistReference;
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> MaxTwist;
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> MaxSwing;

    // degrees off the axis past which the hand's position around the axis turns it, not the hand's rotation
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> FollowPointAngle;

    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> SnapStep;
    public readonly SyncFieldList<floatQ> SnapRotations;
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> SnapRange;

    // per pose in SnapRotations, degrees. poses past the end of this list use SnapRange
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly SyncFieldList<float> SnapRanges;
    public readonly Sync<bool> SnapOnRelease;
    [Quantity(typeof(TimeKind))]
    public readonly Sync<float> SnapTime;

    // haptic tick on the holding hand every HapticStep degrees
    public readonly Sync<TouchHaptics> TurnHaptics;
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> HapticStep;

    // 0 at -MaxTwist to 1 at +MaxTwist so a knob can be read. the holder writes it as it turns, the host whenever it
    // gets turned some other way
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> Value;

    public readonly SyncRef<Grabber> GrabberRef;

    private Slot? _hold;
    private floatQ _startRotation = floatQ.Identity;
    private floatQ _startHand = floatQ.Identity;
    private float _startAngle;
    private bool _byPoint;
    private floatQ _lastTick = floatQ.Identity;

    private Grabber? _lastKnownHolder;
    private bool _settling;
    private float _settleElapsed;
    private floatQ _settleFrom = floatQ.Identity;
    private floatQ _settleTo = floatQ.Identity;

    public GrabHinge()
    {
        AllowGrab = new Sync<bool>(this, true);
        AllowSnatch = new Sync<bool>(this, false);
        HandGrabOnly = new Sync<bool>(this, false);
        GrabPriority = new Sync<int>(this, 0);
        ReleaseOnDisable = new Sync<bool>(this, true);
        BuildersOnly = new Sync<bool>(this, false);
        UserFilter = new Sync<GrabUserFilter>(this, GrabUserFilter.Anyone);
        Axis = new Sync<float3>(this, float3.Up);
        TwistReference = new Sync<float3>(this, float3.Forward);
        MaxTwist = new Sync<float>(this, 180f);
        MaxSwing = new Sync<float>(this, 0f);
        FollowPointAngle = new Sync<float>(this, 20f);
        SnapStep = new Sync<float>(this, 0f);
        SnapRotations = new SyncFieldList<floatQ>(this);
        SnapRange = new Sync<float>(this, 5f);
        SnapRanges = new SyncFieldList<float>(this);
        SnapOnRelease = new Sync<bool>(this, false);
        SnapTime = new Sync<float>(this, 0f);
        TurnHaptics = new Sync<TouchHaptics>(this, TouchHaptics.None);
        HapticStep = new Sync<float>(this, 1f);
        Value = new Sync<float>(this, 0.5f);
        GrabberRef = new SyncRef<Grabber>(this);
    }

    public bool IsGrabbed => GrabberRef.Target != null;
    public Grabber? Grabber => GrabberRef.Target;
    public bool Scalable => false;
    public bool Droppable => false;
    bool IGrabbable.HandGrabOnly => HandGrabOnly.Value;
    int IGrabbable.GrabPriority => GrabPriority.Value;
    public bool CanBeStolen => AllowSnatch.Value;
    public int InteractionTargetPriority => 0;

    // true while the spring back plays on this machine
    public bool IsSettling => _settling;

    public event Action<IGrabbable>? OnLocalGrabbed;
    public event Action<IGrabbable>? OnLocalReleased;

    bool IPermissionGrabSurface.AllowsGrab => !IsDestroyed && Enabled.Value && AllowGrab.Value;
    bool IPermissionGrabSurface.AllowsGrabBy(IPermissionActor actor)
        => actor is User user && PassesUserGates(user) && Slot?.Parent != null && !Slot.LocalRotation.IsDriven;
    bool IPermissionGrabSurface.AllowsSteal => AllowSnatch.Value;
    IPermissionActor? IPermissionGrabSurface.CurrentHolder => GrabberRef.Target?.OwningUser;
    RefID IGrabHolderSurface.GrabHolderRefId => GrabberRef.ReferenceID;

    GrabWriteKind IPermissionGrabSurface.ClassifyGrabWrite(IPermissionTarget? member)
        => ReferenceEquals(member, GrabberRef) ? GrabWriteKind.HolderRef
            : ReferenceEquals(member, Value) ? GrabWriteKind.GrabState
            : GrabWriteKind.None;

    // turning writes rotation only, position and parent stay the owner's
    bool ISlotGrabSurface.MovesSlotMember(Slot slot, IPermissionTarget member)
        => ReferenceEquals(slot, Slot) && ReferenceEquals(member, slot.LocalRotation);

    public InteractionDescription GetInteractionDescription(InteractionBeam laser) => new()
    {
        Name = Slot?.SlotName.Value,
        Cursor = AllowGrab.Value && (!IsGrabbed || AllowSnatch.Value) && PassesUserGates(World?.LocalUser) ? LaserCursor.Grab : LaserCursor.Disabled,
        ForceActivate = false,
    };

    public override void OnAwake()
    {
        base.OnAwake();
        GrabberRef.OnTargetChange += OnHolderChanged;
    }

    public override void OnStart()
    {
        base.OnStart();
        _lastKnownHolder = GrabberRef.Target;
    }

    public bool CanGrab(Grabber grabber)
    {
        if (IsDestroyed || !Enabled.Value || !AllowGrab.Value || Slot?.Parent == null || Slot.LocalRotation.IsDriven)
            return false;
        if (!PassesUserGates(grabber.OwningUser ?? World?.LocalUser))
            return false;
        // Social or Event world, the hosts own turn gets checked here same as Grabbable checks its grab
        if (World is { IsAuthority: true } world && world.DataModelPermissions?.SocialLock == true
            && grabber.OwningUser is { } owner && ReferenceEquals(owner, world.LocalUser) && !GrabberRef.IsWriteAllowed())
            return false;
        var current = GrabberRef.Target;
        if (current == null)
            return true;
        if (!AllowSnatch.Value || ReferenceEquals(current, grabber))
            return false;
        var holder = current.OwningUser;
        return holder == null || !ReferenceEquals(holder, grabber.OwningUser ?? World?.LocalUser);
    }

    public IGrabbable Grab(Grabber grabber, Slot holdSlot, bool suppressEvents = false)
    {
        if (!CanGrab(grabber) || holdSlot == null || holdSlot.IsDestroyed)
            return this;
        var prior = GrabberRef.Target;
        if (prior != null && !ReferenceEquals(prior, grabber))
            prior.NotifyStolen(this);
        using (World?.DataModelPermissions?.EnterSystemBypass())
            GrabberRef.Target = grabber;
        _lastKnownHolder = grabber;
        _hold = holdSlot;
        _settling = false;
        Begin(holdSlot);
        if (!suppressEvents)
            OnLocalGrabbed?.Invoke(this);
        return this;
    }

    public void Release(Grabber grabber, bool suppressEvents = false)
    {
        if (!ReferenceEquals(GrabberRef.Target, grabber))
            return;
        // instant landing is the holder's last write, same batch as the release
        // a timed landing runs after the hand is gone, so OnHolderChanged starts it on every machine
        if (_hold is { IsDestroyed: false } hold && SettlesOnRelease && SnapTime.Value <= 0f && Slot != null)
        {
            Slot.LocalRotation.Value = Snapped(Turned(hold));
            SayValue(Slot.LocalRotation.Value);
        }
        using (World?.DataModelPermissions?.EnterSystemBypass())
            GrabberRef.Target = null!;
        _lastKnownHolder = null;
        _hold = null;
        if (!suppressEvents)
            OnLocalReleased?.Invoke(this);
    }

    public override void OnDisabled()
    {
        base.OnDisabled();
        if (GrabberRef.Target is { } holder && ReleaseOnDisable.Value)
            Release(holder);
    }

    public override void OnDuplicate()
    {
        base.OnDuplicate();
        if (GrabberRef.Value.IsNull)
            return;
        using (World?.DataModelPermissions?.EnterSystemBypass())
            GrabberRef.Target = null!;
    }

    private bool SettlesOnRelease => SnapOnRelease.Value && (SnapStep.Value > 0f || SnapRotations.Count > 0);

    // release fires on every machine. one update later the holder's last rotation has landed, spring back starts
    // from it. a re-grab in between, on any machine, wins
    private void OnHolderChanged(SyncRef<Grabber> reference)
    {
        if (reference.IsInInitPhase)
            return;
        var now = reference.Target;
        var before = _lastKnownHolder;
        _lastKnownHolder = now;
        if (now != null)
        {
            _settling = false;
            return;
        }
        if (before != null && SettlesOnRelease && SnapTime.Value > 0f)
            RunInUpdates(1, BeginSettle);
    }

    private void BeginSettle()
    {
        var slot = Slot;
        if (IsDestroyed || IsGrabbed || slot == null || slot.IsDestroyed || slot.LocalRotation.IsDriven)
            return;
        _settleFrom = slot.LocalRotation.Value;
        _settleTo = Snapped(_settleFrom);
        _settleElapsed = 0f;
        _settling = true;
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        var slot = Slot;
        if (slot == null || slot.IsDestroyed)
            return;
        if (_settling)
        {
            StepSettle(slot, delta);
            return;
        }
        // only the holder's machine has the hand to follow
        if (_hold is not { IsDestroyed: false } hold || GrabberRef.Target == null || slot.LocalRotation.IsDriven)
        {
            // nobody turns it here, the host keeps Value on the turn when something else turned it
            if (World?.IsAuthority == true && !IsGrabbed && !_settling && slot.Parent != null && !slot.LocalRotation.Value.Equals(_said))
                SayValue(slot.LocalRotation.Value);
            return;
        }
        var rotation = Turned(hold);
        if (!SnapOnRelease.Value)
            rotation = Snapped(rotation);
        if (!rotation.Equals(slot.LocalRotation.Value))
        {
            slot.LocalRotation.Value = rotation;
            SayValue(rotation);
            Tick(rotation);
        }
    }

    private floatQ _said = new(float.NaN, float.NaN, float.NaN, float.NaN);

    private void SayValue(in floatQ rotation)
    {
        _said = rotation;
        if (Value.IsDriven)
            return;
        float range = System.Math.Clamp(MaxTwist.Value, 0f, 180f) * (MathF.PI / 180f);
        float value = range > 1e-5f ? System.Math.Clamp((TwistAngle(rotation, AxisNormal()) + range) / (2f * range), 0f, 1f) : 0.5f;
        if (MathF.Abs(value - Value.Value) > 1e-5f)
            Value.Value = value;
    }

    private void StepSettle(Slot slot, float delta)
    {
        if (IsGrabbed || slot.LocalRotation.IsDriven)
        {
            _settling = false;
            return;
        }
        _settleElapsed += delta;
        float t = System.Math.Clamp(_settleElapsed / MathF.Max(SnapTime.Value, 1e-4f), 0f, 1f);
        if (t < 1f)
        {
            slot.LocalRotation.SetValueSilently(floatQ.Slerp(_settleFrom, _settleTo, MathF.Sin(t * MathF.PI * 0.5f)), change: true);
            return;
        }
        _settling = false;
        if (World?.IsAuthority == true)
        {
            slot.LocalRotation.Value = _settleTo;
            SayValue(_settleTo);
        }
        else
            slot.LocalRotation.SetValueSilently(_settleTo, change: true);
    }

    private void Tick(in floatQ rotation)
    {
        var preset = TurnHaptics.Value;
        if (preset == TouchHaptics.None)
            return;
        float step = MathF.Max(HapticStep.Value, 0f);
        if (AngleDegrees(_lastTick, rotation) < step)
            return;
        _lastTick = rotation;
        var grabber = GrabberRef.Target;
        var side = grabber?.Slot?.GetComponentInParents<HandTool>()?.Side.Value ?? Chirality.None;
        Haptics.Pulse(grabber?.OwningUser, side, preset);
    }

    private bool PassesUserGates(User? user)
    {
        if (BuildersOnly.Value && !BuilderAccess.Allows(user))
            return false;
        return UserFilter.Value.Allows(Slot, user);
    }

    private float3 AxisNormal()
    {
        var axis = Axis.Value;
        return axis.LengthSquared > 1e-10f ? axis.Normalized : float3.Up;
    }

    private void Begin(Slot hold)
    {
        var slot = Slot!;
        var parent = slot.Parent!;
        var axis = AxisNormal();
        _startRotation = slot.LocalRotation.Value;
        _lastTick = _startRotation;
        _startHand = parent.GlobalRotation.Inverse * hold.GlobalRotation;
        var toHand = parent.GlobalPointToLocal(hold.GlobalPosition) - slot.LocalPosition.Value;
        float length = toHand.Length;
        float offAxis = length > 1e-6f ? MathF.Acos(System.Math.Clamp(MathF.Abs(float3.Dot(toHand / length, axis)), 0f, 1f)) * (180f / MathF.PI) : 0f;
        _byPoint = offAxis > FollowPointAngle.Value;
        _startAngle = AngleAround(toHand, axis);
    }

    private floatQ Turned(Slot hold)
    {
        var slot = Slot!;
        var parent = slot.Parent!;
        var axis = AxisNormal();
        float turn;
        if (_byPoint)
        {
            var toHand = parent.GlobalPointToLocal(hold.GlobalPosition) - slot.LocalPosition.Value;
            turn = AngleAround(toHand, axis) - _startAngle;
        }
        else
        {
            var change = parent.GlobalRotation.Inverse * hold.GlobalRotation * _startHand.Inverse;
            turn = TwistAngle(change, axis);
        }
        return Limited(floatQ.AxisAngleRad(axis, turn) * _startRotation, axis);
    }

    private floatQ Limited(floatQ rotation, float3 axis)
    {
        float twist = TwistAngle(rotation, axis);
        float maxTwist = MaxTwist.Value * (MathF.PI / 180f);
        if (maxTwist < MathF.PI)
            twist = System.Math.Clamp(twist, -maxTwist, maxTwist);
        var twistOnly = floatQ.AxisAngleRad(axis, TwistAngle(rotation, axis));
        var swing = rotation * twistOnly.Inverse;
        float swingAngle = 2f * MathF.Acos(System.Math.Clamp(MathF.Abs(swing.w), 0f, 1f));
        float maxSwing = MathF.Max(MaxSwing.Value, 0f) * (MathF.PI / 180f);
        if (swingAngle > maxSwing)
            swing = maxSwing <= 0f ? floatQ.Identity : floatQ.Slerp(floatQ.Identity, swing, maxSwing / swingAngle);
        return swing * floatQ.AxisAngleRad(axis, twist);
    }

    // apply snap poses in order so the last pose within reach wins - xlinka
    private floatQ Snapped(floatQ rotation)
    {
        var axis = AxisNormal();
        float step = SnapStep.Value * (MathF.PI / 180f);
        if (step > 0f)
        {
            var angles = rotation.ToEuler();
            rotation = floatQ.Euler(new float3(MathF.Round(angles.x / step) * step, MathF.Round(angles.y / step) * step,
                MathF.Round(angles.z / step) * step));
        }
        for (int i = 0; i < SnapRotations.Count; i++)
        {
            var pose = SnapRotations[i];
            float range = i < SnapRanges.Count ? SnapRanges[i] : SnapRange.Value;
            if (AngleDegrees(rotation, pose) <= range)
                rotation = pose;
        }
        return Limited(rotation, axis);
    }

    private static float AngleDegrees(in floatQ a, in floatQ b)
        => 2f * MathF.Acos(System.Math.Clamp(MathF.Abs(floatQ.Dot(a, b)), 0f, 1f)) * (180f / MathF.PI);

    // signed twist about the axis, radians, within half a turn either way
    private static float TwistAngle(floatQ rotation, float3 axis)
    {
        float along = rotation.x * axis.x + rotation.y * axis.y + rotation.z * axis.z;
        float angle = 2f * MathF.Atan2(along, rotation.w);
        if (angle > MathF.PI)
            angle -= 2f * MathF.PI;
        else if (angle < -MathF.PI)
            angle += 2f * MathF.PI;
        return angle;
    }

    // angle of a direction around the axis from TwistReference, radians
    private float AngleAround(float3 direction, float3 axis)
    {
        var reference = TwistReference.Value - axis * float3.Dot(TwistReference.Value, axis);
        if (reference.LengthSquared < 1e-10f)
        {
            reference = MathF.Abs(axis.y) < 0.9f ? float3.Up : float3.Right;
            reference -= axis * float3.Dot(reference, axis);
        }
        reference = reference.Normalized;
        var side = float3.Cross(axis, reference);
        return MathF.Atan2(float3.Dot(direction, side), float3.Dot(direction, reference));
    }
}
