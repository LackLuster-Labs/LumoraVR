// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI;
using Lumora.Core.Input;
using Lumora.Core.Math;
using Lumora.Script;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components.Touch;

public abstract class TouchProbe : Component, ICustomInspectorUI
{
    // probe idles unless this is the local user
    public readonly SyncRef<User> Owner;

    // for haptics and per-hand filtering
    public readonly Sync<Chirality> Hand;

    // half-angle in degrees off the view direction where contact counts
    // past it only targets that accept out-of-sight touch respond
    [Quantity(typeof(AngleKind), "°", Stored = "deg")]
    public readonly Sync<float> OutOfSightAngle;

    // metres past a surface before the probe drops it
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> MaxPenetration;

    // metres of approach before contact that count as hover
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> HoverMargin;

    private ITouchTarget? _target;
    private bool _contacting;
    private float3 _lastPoint;
    private float3 _lastNormal;
    private float3 _lastDirection = float3.Forward;

    private readonly List<Slot> _excludeBuffer = new(2);

    private TouchRelay? _relay;
    private double _nextRelaySearch;

    private const double RelaySearchInterval = 0.25;
    private const string RelaySlotName = "Touch Relay ";

    protected TouchProbe()
    {
        Owner = new SyncRef<User>(this);
        Hand = new Sync<Chirality>(this, Chirality.None);
        OutOfSightAngle = new Sync<float>(this, 70f);
        MaxPenetration = new Sync<float>(this, 0.05f);
        HoverMargin = new Sync<float>(this, 0.04f);
    }

    // world space
    public abstract float3 TipPosition { get; }

    // world space
    public abstract float3 TipDirection { get; }

    public abstract TouchProbeKind Kind { get; }

    public ITouchTarget? CurrentTarget => _target;

    public bool IsContacting => _contacting;

    // for gizmos and inspector rows
    public float3 CurrentPoint => _lastPoint;

    // return false for no sample, the base turns it into a clean End on whatever was held
    protected abstract bool Sample(out TouchSample sample);

    protected readonly struct TouchSample
    {
        public readonly ITouchTarget Target;
        public readonly float3 Point;
        public readonly float3 Normal;

        // negative while still approaching
        public readonly float Penetration;

        public TouchSample(ITouchTarget target, in float3 point, in float3 normal, float penetration)
        {
            Target = target;
            Point = point;
            Normal = normal;
            Penetration = penetration;
        }
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);

        if (!ShouldRun())
        {
            EndTouch();
            return;
        }

        UpdateTouch();
    }

    public override void OnDisabled() => EndTouch();

    public override void OnDestroy()
    {
        EndTouch();
        base.OnDestroy();
    }

    private bool ShouldRun()
    {
        var world = World;
        if (world == null || world.Focus == World.WorldFocus.Background)
            return false;

        // rig setup binds the owner at attach but mid join the User to UserRoot link can still be null
        // retry here or one shit frame idles the probe for the whole session -xlinka
        var owner = Owner.Target;
        if (owner == null || owner.IsDestroyed)
        {
            BindOwnerFromHierarchy();
            owner = Owner.Target;
        }

        return owner != null && !owner.IsDestroyed && owner == world.LocalUser;
    }

    // public so a rig can drive it manually
    public void UpdateTouch()
    {
        if (!Sample(out var sample) || sample.Target == null)
        {
            EndTouch();
            return;
        }

        var target = sample.Target;
        if (!IsUsable(target) || !target.CanTouch(this))
        {
            EndTouch();
            return;
        }

        float3 tip = TipPosition;
        float3 direction = TipDirection;
        float penetration = MathF.Max(sample.Penetration, 0f);
        bool contacting = sample.Penetration >= 0f;

        // no blind presses behind the user. measure the surface point not the tip
        // a buried tips position tells you fuck all about visibility -xlinka
        if (contacting && !target.AcceptsOutOfSight && IsOutOfSight(sample.Point))
            contacting = false;

        // new target inherits nothing. close the old one first so Begin/End stay paired when a hand sweeps from one
        // control onto the next -xlinka
        bool isNewTarget = !ReferenceEquals(target, _target);
        if (isNewTarget)
            EndTouch();

        TouchPhase hover = isNewTarget ? TouchPhase.Begin : TouchPhase.Stay;
        TouchPhase contact = contacting
            ? (_contacting ? TouchPhase.Stay : TouchPhase.Begin)
            : (_contacting ? TouchPhase.End : TouchPhase.None);

        _target = target;
        _contacting = contacting;
        _lastPoint = sample.Point;
        _lastNormal = sample.Normal;
        _lastDirection = direction;

        Dispatch(target, new TouchContact(
            hover, contact, in sample.Point, in sample.Normal, in tip, in direction,
            penetration, this, Owner.Target));
    }

    // safe to call repeatedly and from teardown
    public void EndTouch()
    {
        var target = _target;
        _target = null;
        bool wasContacting = _contacting;
        _contacting = false;

        // a control disabled or hidden mid-touch still gets its End, without it pads stay touched and plungers
        // pressed until the next touch
        // the relay sends one to a dead control too. only destroyed ones are skipped -xlinka
        if (target == null || target is Component { IsDestroyed: true })
            return;

        float3 tip = TipPosition;
        Dispatch(target, new TouchContact(
            TouchPhase.End,
            wasContacting ? TouchPhase.End : TouchPhase.None,
            in _lastPoint, in _lastNormal, in tip, in _lastDirection,
            0f, this, Owner.Target));
    }

    // one throwing target cant kill the probe or a single shit button freezes both hands for the session -xlinka
    private void Dispatch(ITouchTarget target, in TouchContact contact)
    {
        try
        {
            if (World?.IsAuthority == true || !Relay(target, in contact))
                target.OnTouch(in contact);
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"Touch target {DescribeTarget(target)} threw during OnTouch: {ex}");
        }
    }

    private bool Relay(ITouchTarget target, in TouchContact contact)
    {
        if (target is not TouchControl control || control.RunsOnToucher)
            return false;

        // a closing dispatch can come from OnDisabled or OnDestroy, don't build slots there
        // the relay exists from the opening contact or there was nothing to close
        var relay = ResolveRelay(create: contact.Hover != TouchPhase.End);
        if (relay == null)
            return false;

        // haptics are local hardware, pulse here without waiting on the round trip, it has to be immediate
        if (contact.Hover == TouchPhase.Begin)
            Haptics.Pulse(contact.User, contact.Hand, control.HoverHaptics.Value);
        if (contact.Contact == TouchPhase.Begin || contact.Contact == TouchPhase.End)
            Haptics.Pulse(contact.User, contact.Hand, control.ContactHaptics.Value);

        relay.Publish(control, in contact);
        return true;
    }

    // the probe is a local element, see AvatarAssembler, so it cant carry the signal
    // relay hangs off the replicated node above the probes slot, minted in the local users namespace
    // one per probe kind so a fingertip and a beam can be on two controls at once
    private TouchRelay? ResolveRelay(bool create)
    {
        if (_relay != null && !_relay.IsDestroyed)
            return _relay;
        _relay = null;

        var world = World;
        var parent = Slot?.Parent;
        if (world == null || parent == null || parent.IsDestroyed || parent.ReferenceID.IsLocalID)
            return null;

        // throttled, the rig node can still be syncing in and a miss must not mean a hierarchy search every frame
        double now = world.Time.TotalTime;
        if (now < _nextRelaySearch)
            return null;
        _nextRelaySearch = now + RelaySearchInterval;

        string name = RelaySlotName + Kind;
        var existing = parent.FindChild(name, false)?.GetComponent<TouchRelay>();
        if (existing != null && !existing.IsDestroyed)
        {
            _relay = existing;
            return _relay;
        }

        if (!create || IsDestroyed || !world.IsLocalAllocationReady)
            return null;

        var slot = world.AddLocalUserSlot(parent, name);
        slot.Persistent.Value = false;
        using (world.EnterLocalUserAllocation())
            _relay = slot.AttachComponent<TouchRelay>();
        return _relay;
    }

    private static string DescribeTarget(ITouchTarget target)
        => target is Component component ? component.ParentHierarchyToString() : target.GetType().Name;

    private static bool IsUsable(ITouchTarget target)
        => target is not Component component || (!component.IsDestroyed && component.Enabled.Value && component.Slot?.IsActive == true);

    private bool IsOutOfSight(in float3 point)
    {
        var root = ResolveOwnerRoot();
        if (root == null || root.IsDestroyed)
            return false;

        float3 toPoint = point - root.HeadPosition;
        float length = toPoint.Length;
        if (length < 1e-5f)
            return false;

        float3 forward = root.HeadFacingDirection;
        float forwardLength = forward.Length;
        if (forwardLength < 1e-5f)
            return false;

        float cosine = float3.Dot(toPoint / length, forward / forwardLength);
        float limit = MathF.Cos(MathF.Min(MathF.Max(OutOfSightAngle.Value, 0f), 180f) * (MathF.PI / 180f));
        return cosine < limit;
    }

    protected ITouchTarget? ResolveTarget(Slot? slot)
    {
        var current = slot;
        while (current != null)
        {
            foreach (var candidate in current.GetComponentsImplementing<ITouchTarget>())
            {
                if (candidate is Component component && (component.IsDestroyed || !component.Enabled.Value))
                    continue;
                if (!Accepts(candidate))
                    continue;
                if (!candidate.CanTouch(this))
                    continue;
                return candidate;
            }

            if (!ReferenceEquals(current, slot) && current.GetComponent<Interaction.SearchStop>() != null)
                break;

            current = current.Parent;
        }
        return null;
    }

    private bool Accepts(ITouchTarget target)
        => Kind == TouchProbeKind.Fingertip ? target.AcceptsFingertip : target.AcceptsRemote;

    // the toucher's body, skipped by the probe's casts. without it a fingertip probe hits its own hand collider every frame
    protected IReadOnlyList<Slot> OwnBodyExclusions()
    {
        _excludeBuffer.Clear();
        var rootSlot = ResolveOwnerRoot()?.Slot;
        if (rootSlot != null && !rootSlot.IsDestroyed)
            _excludeBuffer.Add(rootSlot);
        return _excludeBuffer;
    }

    // User.Root is only set on the machine that registered it, the replicated ref is always there. take whichever
    // resolves -xlinka
    private UserRoot? ResolveOwnerRoot()
    {
        var owner = Owner.Target;
        if (owner == null || owner.IsDestroyed)
            return null;
        var root = owner.Root ?? owner.UserRootRef.Target;
        return root != null && !root.IsDestroyed ? root : null;
    }

    public void BuildInspectorBody(UIBuilder ui)
    {
        var owner = Owner.Target;
        InspectorStats.AddRow(ui, TouchLocale.Kind, $"{Kind} / {Hand.Value}");
        InspectorStats.AddRow(ui, TouchLocale.Owner, owner == null
            ? TouchLocale.Unbound
            : owner == World?.LocalUser ? TouchLocale.OwnerLocal(owner.UserName.Value) : TouchLocale.OwnerRemote(owner.UserName.Value));

        var target = CurrentTarget;
        InspectorStats.AddRow(ui, TouchLocale.Target, target is Component component
            ? TouchLocale.TargetOn(component.GetType().Name, component.Slot?.SlotName.Value ?? string.Empty)
            : TouchLocale.None);
        InspectorStats.AddRow(ui, TouchLocale.State, target == null
            ? "-"
            : IsContacting ? TouchLocale.Contacting : TouchLocale.Hovering);

        float3 tip = TipPosition;
        InspectorStats.AddRow(ui, TouchLocale.Tip, $"{tip.x:0.###}, {tip.y:0.###}, {tip.z:0.###}");
        if (target != null)
        {
            float3 gap = CurrentPoint - tip;
            InspectorStats.AddRow(ui, TouchLocale.TipToSurface, TouchLocale.Centimetres(gap.Length * 100f));
        }
    }

    // called by rig setup and again on start, a probe can be built before its user root syncs in
    public void BindOwnerFromHierarchy()
    {
        if (Owner.Target != null && !Owner.Target.IsDestroyed)
            return;

        var user = Slot?.ActiveUserRoot?.ActiveUser;
        // only the wearer binds it. every viewer wrote the same user into someone elses body each frame, refused on
        // a sealed one -xlinka
        if (user != null && ReferenceEquals(user, World?.LocalUser) && Owner.IsWriteAllowedQuietly())
            Owner.Target = user;
    }
}
