// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Touch;
using Lumora.Core.Input;
using Lumora.Core.Math;
using Lumora.Warden;
using Lumora.Script;

namespace Lumora.Core.Components.Interaction;

// the holder writes this slots position and Value, the host updates Value when the position changes from outside
// the holder gate grants nothing else
[ComponentCategory("Interaction/Grabbables")]
[SingleInstancePerSlot]
public sealed class GrabSlider : Component, IGrabbable, ISlotGrabSurface, IGrabHolderSurface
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

    // in the parent's space, Value 0 at Start and 1 a Length along Axis
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float3> Start;
    public readonly Sync<float3> Axis;
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Length;

    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> Value;

    // whole steps of Value, then the listed values, each taken within SnapRange
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> SnapStep;
    public readonly SyncFieldList<float> SnapValues;
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> SnapRange;
    public readonly Sync<bool> SnapOnRelease;

    // a tick on the holding hand every HapticStep of Value
    public readonly Sync<TouchHaptics> SlideHaptics;
    [Range(0f, 1f, "0.00")]
    public readonly Sync<float> HapticStep;

    public readonly SyncRef<Grabber> GrabberRef;

    private Slot? _hold;
    private float3 _grabOffset;
    private float _lastTick;
    private float3 _placed = new(float.NaN, float.NaN, float.NaN);

    public GrabSlider()
    {
        AllowGrab = new Sync<bool>(this, true);
        AllowSnatch = new Sync<bool>(this, false);
        HandGrabOnly = new Sync<bool>(this, false);
        GrabPriority = new Sync<int>(this, 0);
        ReleaseOnDisable = new Sync<bool>(this, true);
        BuildersOnly = new Sync<bool>(this, false);
        UserFilter = new Sync<GrabUserFilter>(this, GrabUserFilter.Anyone);
        Start = new Sync<float3>(this, float3.Zero);
        Axis = new Sync<float3>(this, float3.Right);
        Length = new Sync<float>(this, 0.2f);
        Value = new Sync<float>(this, 0f);
        SnapStep = new Sync<float>(this, 0f);
        SnapValues = new SyncFieldList<float>(this);
        SnapRange = new Sync<float>(this, 0.05f);
        SnapOnRelease = new Sync<bool>(this, false);
        SlideHaptics = new Sync<TouchHaptics>(this, TouchHaptics.None);
        HapticStep = new Sync<float>(this, 0.1f);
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

    public event Action<IGrabbable>? OnLocalGrabbed;
    public event Action<IGrabbable>? OnLocalReleased;

    bool IPermissionGrabSurface.AllowsGrab => !IsDestroyed && Enabled.Value && AllowGrab.Value;
    bool IPermissionGrabSurface.AllowsGrabBy(IPermissionActor actor)
        => actor is User user && PassesUserGates(user) && Slot?.Parent != null && !Blocked;
    bool IPermissionGrabSurface.AllowsSteal => AllowSnatch.Value;
    IPermissionActor? IPermissionGrabSurface.CurrentHolder => GrabberRef.Target?.OwningUser;
    RefID IGrabHolderSurface.GrabHolderRefId => GrabberRef.ReferenceID;

    GrabWriteKind IPermissionGrabSurface.ClassifyGrabWrite(IPermissionTarget? member)
        => ReferenceEquals(member, GrabberRef) ? GrabWriteKind.HolderRef
            : ReferenceEquals(member, Value) ? GrabWriteKind.GrabState
            : GrabWriteKind.None;

    // sliding moves the position alone, turn size and parent stay the owner's
    bool ISlotGrabSurface.MovesSlotMember(Slot slot, IPermissionTarget member)
        => ReferenceEquals(slot, Slot) && ReferenceEquals(member, slot.LocalPosition);

    private bool Blocked => Slot == null || Slot.LocalPosition.IsDriven || Value.IsDriven;

    public InteractionDescription GetInteractionDescription(InteractionBeam laser) => new()
    {
        Name = Slot?.SlotName.Value,
        Cursor = AllowGrab.Value && (!IsGrabbed || AllowSnatch.Value) && PassesUserGates(World?.LocalUser) ? LaserCursor.Grab : LaserCursor.Disabled,
        ForceActivate = false,
    };

    public override void OnAttach()
    {
        base.OnAttach();
        if (Slot != null)
            Start.Value = Slot.LocalPosition.Value;
    }

    public bool CanGrab(Grabber grabber)
    {
        if (IsDestroyed || !Enabled.Value || !AllowGrab.Value || Slot?.Parent == null || Blocked)
            return false;
        if (!PassesUserGates(grabber.OwningUser ?? World?.LocalUser))
            return false;
        // in a Social or Event world the host's own slide gets judged here, same as Grabbable judges its grab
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
        _hold = holdSlot;
        var parent = Slot!.Parent!;
        _grabOffset = Slot.LocalPosition.Value - parent.GlobalPointToLocal(holdSlot.GlobalPosition);
        _lastTick = Value.Value;
        if (!suppressEvents)
            OnLocalGrabbed?.Invoke(this);
        return this;
    }

    public void Release(Grabber grabber, bool suppressEvents = false)
    {
        if (!ReferenceEquals(GrabberRef.Target, grabber))
            return;
        // the landing is the holder's last write, in the same batch as letting go
        if (_hold is { IsDestroyed: false } hold && SnapOnRelease.Value && Slot != null && !Blocked)
            Place(Snapped(Slid(hold)));
        using (World?.DataModelPermissions?.EnterSystemBypass())
            GrabberRef.Target = null!;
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

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        var slot = Slot;
        if (slot == null || slot.IsDestroyed || slot.Parent == null)
            return;
        if (_hold is { IsDestroyed: false } hold && GrabberRef.Target != null)
        {
            if (Blocked)
                return;
            float value = Slid(hold);
            if (!SnapOnRelease.Value)
                value = Snapped(value);
            Place(value);
            return;
        }
        // nobody slides it here, the host keeps Value on the handle when something else moved it
        if (World?.IsAuthority != true || IsGrabbed || Value.IsDriven)
            return;
        var at = slot.LocalPosition.Value;
        if (at == _placed)
            return;
        _placed = at;
        float on = ValueAt(at);
        if (MathF.Abs(on - Value.Value) > 1e-5f)
            Value.Value = on;
    }

    private void Place(float value)
    {
        var slot = Slot!;
        var at = Start.Value + AxisNormal() * (value * Length.Value);
        _placed = at;
        if (slot.LocalPosition.Value != at)
            slot.LocalPosition.Value = at;
        if (MathF.Abs(Value.Value - value) > 1e-6f)
        {
            Value.Value = value;
            Tick(value);
        }
    }

    private float Slid(Slot hold)
    {
        var parent = Slot!.Parent!;
        return ValueAt(parent.GlobalPointToLocal(hold.GlobalPosition) + _grabOffset);
    }

    private float ValueAt(float3 local)
    {
        float length = Length.Value;
        if (!(MathF.Abs(length) > 1e-6f) || !float.IsFinite(length))
            return 0f;
        float along = float3.Dot(local - Start.Value, AxisNormal()) / length;
        return float.IsFinite(along) ? System.Math.Clamp(along, 0f, 1f) : 0f;
    }

    // whole steps first then the values in reach in order, so the last one in reach wins
    private float Snapped(float value)
    {
        float step = SnapStep.Value;
        if (step > 0f && float.IsFinite(step))
            value = MathF.Round(value / step) * step;
        for (int i = 0; i < SnapValues.Count; i++)
        {
            if (MathF.Abs(value - SnapValues[i]) <= SnapRange.Value)
                value = SnapValues[i];
        }
        return System.Math.Clamp(value, 0f, 1f);
    }

    private void Tick(float value)
    {
        var preset = SlideHaptics.Value;
        if (preset == TouchHaptics.None)
            return;
        if (MathF.Abs(value - _lastTick) < MathF.Max(HapticStep.Value, 0f))
            return;
        _lastTick = value;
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
        return axis.LengthSquared > 1e-10f ? axis.Normalized : float3.Right;
    }
}
