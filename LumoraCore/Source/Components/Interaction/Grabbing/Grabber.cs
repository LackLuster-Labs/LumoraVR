// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components.Touch;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Interaction;

// candidate selection happens outside Grabber
// TODO - xlinka: no support for items held externally
[ComponentCategory("Interaction")]
public class Grabber : Component
{
    private readonly List<IGrabbable> _grabbed = new();
    private Slot? _holderSlot;

    // drop target search radius on release -xlinka
    private const float ReleaseCheckRadius = 1.5f;

    // DISPENSE REQUESTS
    // only the hands own user writes, only the authority acts, at most 10 a second per hand -xlinka
    [NonPersistent]
    public readonly SyncRef<GrabSpawnerBase> DispenseFrom = new();

    [NonPersistent]
    public readonly Sync<int> DispenseCount = new();

    private const double DispenseInterval = 0.1;
    private const double DispenseWait = 5.0;
    private int _dispenseSeen;
    private double _lastServed = double.NegativeInfinity;
    private bool _awaitingDispense;
    private bool _dispenseLetGo;
    private double _requestedAt;

    // lazy, makes a child "Holder" slot the first time something gets grabbed -xlinka
    public Slot? HolderSlot
    {
        get
        {
            if (_holderSlot != null && !_holderSlot.IsRemoved) return _holderSlot;
            if (Slot == null || Slot.IsRemoved) return null;
            // the hosts own hand gets made in the host rig scope, World.EnterHostRigScope
            using (World?.EnterHostRigScope(Slot))
                _holderSlot = Slot.AddSlot("Holder");
            return _holderSlot;
        }
    }

    // A remote hand has no local cache. Reading HolderSlot there would create another holder.
    internal static bool IsHolderSlot(Slot? slot)
        => slot?.Parent?.GetComponent<Grabber>() is { } hand
            && (ReferenceEquals(slot, hand._holderSlot) || slot.Name.Value == "Holder");

    // where this hand holds things on any machine, other machines find the synced Holder child
    internal Slot? HeldAt => ReferenceEquals(OwningUser, World?.LocalUser) ? HolderSlot : Slot?.FindChild("Holder", false) ?? Slot;

    // parts this hand holds in place on someone, moved after it on every machine
    private List<Grabbable>? _inPlace;

    internal void HoldInPlace(Grabbable part)
    {
        _inPlace ??= new List<Grabbable>(1);
        if (!_inPlace.Contains(part))
            _inPlace.Add(part);
    }

    internal void LetGoInPlace(Grabbable part) => _inPlace?.Remove(part);

    public User? OwningUser => Slot?.ActiveUser;

    public IReadOnlyList<IGrabbable> GrabbedObjects
    {
        get { CleanupGrabbed(); return _grabbed; }
    }

    public bool IsHoldingObjects
    {
        get { CleanupGrabbed(); return _grabbed.Count > 0; }
    }

    // TWO-HAND SCALING
    // scales the first hands holder, baked into the object on release. local state on both hands, only holder scale
    // writes replicate -xlinka
    private const float MinScaleGrabDistance = 0.05f; // holders nearly touching at start would explode the ratio
    private const float MinScaleFactor = 0.02f;
    private const float MaxScaleFactor = 50f;

    private Grabber? _scaleReference;
    private float3 _baseScale;
    private float _baseDistance;

    public bool IsScaling => _scaleReference != null;

    public Grabber? ScaleReference => _scaleReference;

    // per-gesture extra stretch limit, the userspace pointer keeps a carried panel between readable and not
    // swallowing the view
    // 0 = no limit, every new gesture starts with none -xlinka
    private float _gestureMinFactor;
    private float _gestureMaxFactor;

    public void LimitScaleFactor(float min, float max)
    {
        _gestureMinFactor = min;
        _gestureMaxFactor = max;
    }

    private sealed class Hold
    {
        // THROW HAND-OFF
        // sampled per held object not the hand so desktop push/pull and in-hand alignment reach the throw
        public readonly MotionWindow Motion;
        public float3 HolderScaleAtGrab = float3.One;

        public PhysicsGrab.Stuck Stuck;

        public Hold(MotionWindow? motion = null) => Motion = motion ?? new MotionWindow();
    }

    private readonly Dictionary<IGrabbable, Hold> _holds = new();

    // held without a grab, a tool a grab of this hand equipped. its motion is kept like a held object's so the grab
    // that hands it back lets go with the throw the hand gave it -xlinka
    private Slot? _externallyHeld;
    private MotionWindow? _externalMotion;

    internal void HoldExternally(Slot? slot)
    {
        _externallyHeld = slot;
        _externalMotion = slot != null ? new MotionWindow() : null;
    }

    private MotionWindow? TakeExternalMotion(IGrabbable grabbed)
    {
        if (_externalMotion == null || grabbed is not Component { Slot: { } slot } || !ReferenceEquals(slot, _externallyHeld))
            return null;
        var motion = _externalMotion;
        _externallyHeld = null;
        _externalMotion = null;
        return motion;
    }

    // scale reference on the other hand = throw without angular hand-off, stretching rolls the wrist into a shit
    // tumble
    // remembered so letting go just before the hold still counts -xlinka
    private const float ScaleAssistMemory = 0.25f;
    private double _scaleAssistedStamp = double.NegativeInfinity;

    // bounds that meet or cross pin the factor to one value, this role doesnt resize -xlinka
    public bool CanScaleHeldObjects
    {
        get
        {
            CleanupGrabbed();
            if (_grabbed.Count == 0) return false;
            for (int i = 0; i < _grabbed.Count; i++)
            {
                if (!_grabbed[i].Scalable) return false;
            }
            return !RoleScaleIsPinned();
        }
    }

    public bool TryGrab(IGrabbable target) => TryGrab(target, out _);

    // held can differ from target, a dispenser hands back a copy, so read held not target
    // a grab that became a scale reference reports its target with IsScaling set, object stays in the other hand
    // quiet = no grab events and no pulse, for a hand taking back what it already had in another form -xlinka
    public bool TryGrab(IGrabbable target, out IGrabbable? held, bool quiet = false)
    {
        held = null;
        if (target == null) return false;

        // second hand of the SAME user on a load the other hand may scale is the resize gesture, not a steal
        // runs before CanGrab so arbitration/steal rules never see it
        if (IsScaleReferenceCandidate(target))
        {
            if (IsScaling || !BeginScaleReference(target.Grabber!)) return false;
            held = target;
            return true;
        }

        if (!target.CanGrab(this)) return false;

        var holder = HolderSlot;
        if (holder == null) return false;

        var grabbed = target.Grab(this, holder, quiet);
        if (grabbed == null) return false;

        // only record it if we really hold it. a contested grab the host rejected leaves the holder ref elsewhere
        // CleanupGrabbed would drop it anyway, so don't claim it -xlinka
        bool isHeld = Has(grabbed);
        if (!isHeld) return false;

        if (!_grabbed.Contains(grabbed)) _grabbed.Add(grabbed);
        // fresh record per hold, motion before the grab isn't a throw
        _holds[grabbed] = new Hold(TakeExternalMotion(grabbed)) { HolderScaleAtGrab = holder.LocalScale.Value };
        held = grabbed;
        if (!quiet)
            Pulse(TouchHaptics.Medium);
        return true;
    }

    private void Pulse(TouchHaptics preset)
    {
        if (Slot == null)
            return;
        if (Slot.GetComponentInParents<HandTool>() is { } hand)
            Haptics.Pulse(OwningUser, hand.Side.Value, preset);
        else if (Slot.GetComponent<UserspacePointer>() is { } pointer)
            Haptics.Pulse(pointer.Side.Value, preset);
    }

    public bool TryGrabNearby(float3 point, float radius, out IGrabbable? grabbed)
    {
        grabbed = null;
        var candidates = new List<(IGrabbable Grabbable, bool Now, float DistSq)>();
        if (!GatherNearby(point, radius, candidates)) return false;

        int? taken = null;
        foreach (var (candidate, _, _) in candidates)
        {
            if (taken.HasValue && candidate.GrabPriority != taken.Value) break;
            if (UnderAnother(candidate, candidates)) continue;

            // report what ended up in the hand, a dispenser returns a fresh copy and the callers alignment acts on that
            if (!TryGrab(candidate, out var held) || held == null) continue;
            grabbed ??= held;
            taken = candidate.GrabPriority;
            // a second hand on the other hand's load is a resize, not a grab of everything around it
            if (IsScaling) break;
        }
        return grabbed != null;
    }

    // a pinch takes one thing, the sphere grows from the point a centimetre at a time
    // first size that touches anything takeable returns only the best of what it touched -xlinka
    public bool TryGrabNearest(float3 point, float radius, out IGrabbable? grabbed)
    {
        grabbed = null;
        var candidates = new List<(IGrabbable Grabbable, bool Now, float DistSq)>();
        for (float step = radius / 9f, reach = step; reach <= radius * 1.0001f; reach += step * 2f)
        {
            candidates.Clear();
            if (!GatherNearby(point, reach, candidates))
                continue;
            foreach (var (candidate, _, _) in candidates)
            {
                if (UnderAnother(candidate, candidates)) continue;
                if (TryGrab(candidate, out var held) && held != null)
                {
                    grabbed = held;
                    return true;
                }
            }
        }
        return false;
    }

    // best first, takeable now then higher grab priority then nearer
    private bool GatherNearby(float3 point, float radius, List<(IGrabbable Grabbable, bool Now, float DistSq)> candidates)
    {
        var world = World;
        if (world?.Physics == null) return false;

        var hits = new List<Slot>();
        // orbs, grab handles and query-only parts hold by Trigger colliders so the overlap has to include triggers -xlinka
        world.Physics.OverlapSphere(point, radius, hits, hitTriggers: true);
        if (hits.Count == 0) return false;

        foreach (var slot in hits)
        {
            var candidate = FindGrabbableInParents(slot);
            if (candidate == null) continue;

            // never grab our own hand rig
            if (candidate is Component cc && cc.Slot != null && cc.Slot.IsDescendantOf(Slot)) continue;

            float distSq = (slot.GlobalPosition - point).LengthSquared;
            int at = candidates.FindIndex(c => ReferenceEquals(c.Grabbable, candidate));
            if (at < 0)
                candidates.Add((candidate, candidate.CanGrab(this), distSq));
            else if (distSq < candidates[at].DistSq)
                candidates[at] = (candidate, candidates[at].Now, distSq);
        }
        if (candidates.Count == 0) return false;

        candidates.Sort((a, b) => a.Now != b.Now ? (a.Now ? -1 : 1)
            : a.Grabbable.GrabPriority != b.Grabbable.GrabPriority ? b.Grabbable.GrabPriority.CompareTo(a.Grabbable.GrabPriority)
            : a.DistSq.CompareTo(b.DistSq));
        return true;
    }

    private bool UnderAnother(IGrabbable candidate, List<(IGrabbable Grabbable, bool Now, float DistSq)> candidates)
    {
        if (candidate is not Component { Slot: { } slot }) return false;
        foreach (var (other, now, _) in candidates)
        {
            if (!ReferenceEquals(other, candidate) && now && other.GrabPriority == candidate.GrabPriority
                && other is Component { Slot: { } otherSlot } && slot.IsDescendantOf(otherSlot))
                return true;
        }
        return false;
    }

    // first takeable grabbable up from the hit slot. stops at a SearchStop, another rigs boundary, except on the hit
    // slot itself
    // like HandTool.FindBestGrabbable but does NOT exclude HandGrabOnly, touch is the physical path -xlinka
    private IGrabbable? FindGrabbableInParents(Slot? hitSlot)
    {
        var current = hitSlot;
        while (current != null && !current.IsRemoved && !current.IsRootSlot)
        {
            if (!ReferenceEquals(current, hitSlot) && current.GetComponent<SearchStop>() != null)
                break;

            // nothing at or above a grab block is offered from below it
            if (current.GetComponent<GrabGuard>() is { IsDestroyed: false } block && block.Enabled.Value)
                return null;

            foreach (var g in current.GetComponentsImplementing<IGrabbable>())
            {
                if (g.CanGrab(this) || IsScaleReferenceCandidate(g)) return g;
            }

            if (OwnParts.IsBody(current))
                break;
            current = current.Parent;
        }
        return null;
    }

    // a Grabbable calls this when the host gave it to another holder, drop our claim so we stop driving its transform -xlinka
    internal void NotifyStolen(IGrabbable target)
    {
        _grabbed.Remove(target);
        _holds.Remove(target);
    }

    internal bool Lists(Grabbable? item) => item is { IsDestroyed: false } && _grabbed.Contains(item);

    // a physics held item can be in more than one hand
    private bool Has(IGrabbable target)
        => ReferenceEquals(target.Grabber, this) || target is Grabbable grabbable && grabbable.IsHeldBy(this);

    // replicated holder ref is the source of truth, stolen host-rejected or released elsewhere -xlinka
    private void CleanupGrabbed()
    {
        for (int i = _grabbed.Count - 1; i >= 0; i--)
        {
            var g = _grabbed[i];
            if (g == null || (g is Component c && c.IsDestroyed) || !Has(g))
            {
                if (g != null) _holds.Remove(g);
                _grabbed.RemoveAt(i);
            }
        }
    }

    public void Release(IGrabbable target)
    {
        if (ReleaseHeld(target))
            Pulse(TouchHaptics.Light);
    }

    private bool ReleaseHeld(IGrabbable target)
    {
        if (target == null || !_grabbed.Remove(target)) return false;
        if (target is Component { IsDestroyed: true } || !Has(target))
        {
            _holds.Remove(target);
            return false;
        }
        // only a helping hand, the holder keeps it and nothing was dropped
        if (!ReferenceEquals(target.Grabber, this))
        {
            _holds.Remove(target);
            target.Release(this);
            return true;
        }

        StageReleaseMomentum(target);
        _holds.Remove(target, out var hold);
        target.Release(this);
        RecordScaleUndo(target, hold);
        return true;
    }

    // no throw no pulse no release events, the hand keeps what it took as something else like a tool it equips
    internal void ReleaseQuietly(IGrabbable target)
    {
        if (target == null || !_grabbed.Remove(target)) return;
        _holds.Remove(target);
        target.Release(this, suppressEvents: true);
    }

    // held by THIS users OTHER hand with a resizable load = the two-hand resize
    // CanGrab rejects same-user steals on purpose so the candidate filters must accept these or the second grip never
    // reaches TryGrab, fragile as shit -xlinka
    internal bool IsScaleCandidate(IGrabbable target) => IsScaleReferenceCandidate(target);

    private bool IsScaleReferenceCandidate(IGrabbable target)
        => target.Grabber is { } other && !ReferenceEquals(other, this)
           && other.OwningUser != null && ReferenceEquals(other.OwningUser, OwningUser)
           && (other.CanScaleHeldObjects || (other.CanShareHold && other.BeamLength <= 0f));

    // TWO HANDS ON ONE LOAD
    // the same persons other hand on what this hand holds carries it too, each hand keeps the hold it took and the load
    // sits halfway between the two. a load held by its physics is left to the pulls, each hand pulls at its own spot
    // hands only, a userspace pointer places its own holder - xlinka
    internal bool CanShareHold
    {
        get
        {
            CleanupGrabbed();
            if (_grabbed.Count == 0 || !IsHand)
                return false;
            // plain items riding in the holder, a handle or a body on its pulls moves its own way
            for (int i = 0; i < _grabbed.Count; i++)
            {
                if (_grabbed[i] is not Grabbable { HeldWithPhysics.Value: false } item || !ReferenceEquals(item.Slot?.Parent, _holderSlot))
                    return false;
            }
            return true;
        }
    }

    private bool? _isHand;
    private bool IsHand => _isHand ??= Slot?.GetComponentInParents<HandTool>() != null;

    // the grip between the hands as each hand held it when the second took hold, where that grip sits in the holder,
    // and how far apart the hands were. the load turns and stretches about the middle of the two hands - xlinka
    private float3 _ownHoldAt, _partnerHoldAt, _gripInHolder;
    private floatQ _ownHoldTurn = floatQ.Identity, _partnerHoldTurn = floatQ.Identity;
    private float _baseHandDistance;

    private bool BeginScaleReference(Grabber partner)
    {
        if (partner.IsDestroyed || HolderSlot == null || partner.HolderSlot == null)
            return false;

        _scaleReference = partner;
        _gestureMinFactor = 0f;
        _gestureMaxFactor = 0f;
        _baseScale = partner.HolderSlot.LocalScale.Value;
        _baseDistance = HolderDistanceTo(partner);
        if (_baseDistance < MinScaleGrabDistance)
            _baseDistance = MinScaleGrabDistance;
        var held = partner.HolderSlot;
        var grip = float3.Lerp(Slot.GlobalPosition, partner.Slot.GlobalPosition, 0.5f);
        var turn = held.GlobalRotation;
        _partnerHoldAt = partner.Slot.GlobalPointToLocal(grip);
        _partnerHoldTurn = partner.Slot.GlobalRotationToLocal(turn);
        _ownHoldAt = Slot.GlobalPointToLocal(grip);
        _ownHoldTurn = Slot.GlobalRotationToLocal(turn);
        _gripInHolder = held.GlobalPointToLocal(grip);
        _baseHandDistance = MathF.Max(MinScaleGrabDistance, float3.Distance(Slot.GlobalPosition, partner.Slot.GlobalPosition));
        partner.NoteScaleAssist();
        Pulse(TouchHaptics.Medium);
        return true;
    }

    // touch holds only, on a beam each hand places its own holder - xlinka
    private bool SharesHold(Grabber partner)
        => BeamLength <= 0f && partner.BeamLength <= 0f && IsHand && partner.CanShareHold && partner.Slot is { IsRemoved: false };

    private void ShareHold(Grabber partner, Slot holder)
    {
        var other = partner.Slot;
        var fromPartner = other.LocalPointToGlobal(_partnerHoldAt);
        var fromHere = Slot.LocalPointToGlobal(_ownHoldAt);
        var partnerTurn = (other.GlobalRotation * _partnerHoldTurn).Normalized;
        var ownTurn = (Slot.GlobalRotation * _ownHoldTurn).Normalized;
        var at = float3.Lerp(fromPartner, fromHere, 0.5f);
        var turn = floatQ.Slerp(partnerTurn, ownTurn, 0.5f).Normalized;
        var size = holder.GlobalScale;
        var reach = turn * new float3(_gripInHolder.x * size.x, _gripInHolder.y * size.y, _gripInHolder.z * size.z);
        at -= reach;
        if (!float.IsFinite(at.x) || !float.IsFinite(at.y) || !float.IsFinite(at.z) || !float.IsFinite(turn.w))
            return;
        holder.GlobalRotation = turn;
        holder.GlobalPosition = at;
    }

    // after the hands took this frame's pose, a carry between them would trail a frame behind otherwise - xlinka
    public override void OnLateUpdate(float delta)
    {
        base.OnLateUpdate(delta);
        if (_scaleReference is { IsDestroyed: false } partner && partner.HolderSlot is { IsRemoved: false } holder && SharesHold(partner))
            ShareHold(partner, holder);
        // a part can drop out of the list while following, walk a copy
        if (_inPlace is { Count: > 0 } held)
        {
            foreach (var part in held.ToArray())
            {
                if (!part.FollowHand(this))
                    held.Remove(part);
            }
        }
    }

    public void NoteScaleAssist()
    {
        _scaleAssistedStamp = World?.Time.TotalTime ?? 0d;
    }

    public override void OnStart()
    {
        base.OnStart();
        // the count already there when the authority first sees this hand is old requests, ignore it
        _dispenseSeen = DispenseCount.Value;
    }

    public override void OnUpdate(float delta)
    {
        SampleHeldMotion();
        UpdateScaleReference();
        UpdatePhysicsHolds();
        // the authority serves the world's dispensers, a wearer's machine the ones they wear
        if (DispenseCount.Value != _dispenseSeen)
        {
            if (World?.IsAuthority == true || DispenseFrom.Target is { IsDestroyed: false } asked && asked.ServesHere(this))
                ServeDispense();
            else
                _dispenseSeen = DispenseCount.Value;
        }
    }

    // same grip requesting twice, touch grab then laser, sends one request
    internal void RequestDispense(GrabSpawnerBase spawner)
    {
        double now = World?.Time.TotalTime ?? 0d;
        if (_awaitingDispense && !_dispenseLetGo && ReferenceEquals(DispenseFrom.Target, spawner) && now - _requestedAt < 0.5)
            return;
        if (!ReferenceEquals(DispenseFrom.Target, spawner))
            DispenseFrom.Target = spawner;
        DispenseCount.Value = DispenseCount.Value + 1;
        _awaitingDispense = true;
        _dispenseLetGo = false;
        _requestedAt = now;
    }

    private void ServeDispense()
    {
        _dispenseSeen = DispenseCount.Value;
        double now = World!.Time.TotalTime;
        if (now - _lastServed < DispenseInterval)
            return;
        var owner = OwningUser;
        if (owner == null || ReferenceEquals(owner, World.LocalUser) || DispenseFrom.Target is not { IsDestroyed: false } spawner)
            return;
        _lastServed = now;
        spawner.DispenseFor(this);
    }

    // the copy a wearer's machine made for this hand off the wearer's own dispenser, taken here like a plain grab
    internal bool TakeDispensed(GrabSpawnerBase spawner, Grabbable copy)
    {
        double now = World?.Time.TotalTime ?? 0d;
        if (!_awaitingDispense || now - _requestedAt > DispenseWait || !ReferenceEquals(DispenseFrom.Target, spawner))
            return false;
        bool letGo = _dispenseLetGo;
        _awaitingDispense = false;
        _dispenseLetGo = false;
        return !letGo && TryGrab(copy);
    }

    internal bool Adopt(IGrabbable grabbable)
    {
        if (_grabbed.Contains(grabbable))
            return false;
        double now = World?.Time.TotalTime ?? 0d;
        if (!_awaitingDispense || now - _requestedAt > DispenseWait)
            return false;
        bool letGo = _dispenseLetGo;
        _awaitingDispense = false;
        _dispenseLetGo = false;
        if (letGo)
        {
            RunInUpdates(1, () =>
            {
                if (ReferenceEquals(grabbable.Grabber, this))
                    grabbable.Release(this);
            });
            return false;
        }
        _grabbed.Add(grabbable);
        _holds[grabbable] = new Hold { HolderScaleAtGrab = _holderSlot?.LocalScale.Value ?? float3.One };
        return true;
    }

    // the item isnt parented to the hand, so its scale, coming along on a teleport and letting go when its
    // stuck are all handled here - xlinka
    private Slot? _standing;
    private float3 _stoodAt;
    private floatQ _stoodTurned = floatQ.Identity;
    private float _strode;
    private float _turned;

    // metres between the hand and what it holds on a beam, 0 for a touch
    internal float BeamLength { get; set; }

    private void UpdatePhysicsHolds()
    {
        bool any = false;
        for (int i = 0; i < _grabbed.Count && !any; i++)
            any = _grabbed[i] is Grabbable { HeldWithPhysics.Value: true };
        if (!any || World is not { } world || OwningUser is not { } owner || !ReferenceEquals(owner, world.LocalUser))
        {
            _standing = null;
            return;
        }
        bool put = WasPut(out var from, out var fromTurn, out var to, out var toTurn);
        float size = Slot.ActiveUserRoot?.GlobalScale ?? 1f;
        for (int i = _grabbed.Count - 1; i >= 0; i--)
        {
            if (i >= _grabbed.Count || _grabbed[i] is not Grabbable { HeldWithPhysics.Value: true } item)
                continue;
            bool holds = ReferenceEquals(item.GrabberRef.Target, this);
            if (holds && PhysicsGrab.Missing(item) != null)
            {
                item.HoldPlainly(this);
                continue;
            }
            if (item.PullOf(this) is not { } pull || PhysicsGrab.BodyOf(item) is not { } body)
                continue;
            if (holds)
            {
                if (put)
                    Bring(item, body, pull, from, fromTurn, to, toTurn);
                FollowSize(item.Slot, pull.Slot.GlobalScale);
            }
            if (!pull.Spots(out var spot, out var hand) || !_holds.TryGetValue(item, out var hold))
                continue;
            // the body is already stepped for the next frame, in a fast vehicle thats a real gap
            float limit = PhysicsGrab.Limit(item, size, BeamLength);
            if (limit > 0f)
                limit += pull.Ride.Length * RideSlack;
            if (hold.Stuck.Check(world.Time.TotalTime, spot, hand, limit))
                Release(item);
        }
    }

    private static void FollowSize(Slot slot, in float3 wanted)
    {
        var now = slot.GlobalScale;
        float off = MathF.Max(MathF.Abs(now.x - wanted.x), MathF.Max(MathF.Abs(now.y - wanted.y), MathF.Abs(now.z - wanted.z)));
        float size = MathF.Max(MathF.Abs(wanted.x), MathF.Max(MathF.Abs(wanted.y), MathF.Abs(wanted.z)));
        if (off > size * 1e-4f && float.IsFinite(size) && size > 0f)
            slot.GlobalScale = wanted;
    }

    // metres and radians moved in one frame to count as a teleport or a snap turn
    // walking, falling and turning stay under it
    private const float PutFar = 0.3f;
    private const float PutTurn = 0.14f;

    // seconds, extra let go distance per ride speed so a fast vehicle doesnt shake the item off
    private const float RideSlack = 0.06f;

    private bool WasPut(out float3 from, out floatQ fromTurn, out float3 to, out floatQ toTurn)
    {
        var root = Slot.ActiveUserRoot?.Slot;
        from = _stoodAt;
        fromTurn = _stoodTurned;
        to = root?.GlobalPosition ?? float3.Zero;
        toTurn = root?.GlobalRotation ?? floatQ.Identity;
        bool known = root != null && ReferenceEquals(root, _standing);
        _standing = root;
        _stoodAt = to;
        _stoodTurned = toTurn;
        if (!known)
        {
            _strode = _turned = 0f;
            return false;
        }
        float strode = float3.Distance(from, to), turned = Lumora.Core.Physics.GripSolve.Between(fromTurn, toTurn).Length;
        // a turn about the head moves the feet along with it, so either one is enough
        bool put = strode > PutFar && strode > _strode * 3f + 0.1f || turned > PutTurn && turned > _turned * 3f + 0.07f;
        _strode = put ? 0f : strode;
        _turned = put ? 0f : turned;
        return put;
    }

    // a teleport takes the physics held item along with the user, unless its on a joint
    private void Bring(Grabbable item, RigidBody body, GripPull pull, in float3 from, in floatQ fromTurn, in float3 to, in floatQ toTurn)
    {
        pull.Feed.Moved(pull.Slot.GlobalPosition, pull.Slot.GlobalRotation);
        if (PhysicsGrab.OnJoint(body) || !body.IsSimulationOwner)
            return;
        body.RefreshPose();
        var turn = (toTurn * fromTurn.Inverse).Normalized;
        var linear = body.LinearVelocity.Value;
        var angular = body.AngularVelocity.Value;
        body.Teleport(to + turn * (item.Slot.GlobalPosition - from), (turn * item.Slot.GlobalRotation).Normalized);
        body.SetVelocities(turn * linear, turn * angular);
    }

    private void SampleHeldMotion()
    {
        // also the only guaranteed per-frame prune of the window map, a destroyed or stolen object leaves its entry
        // behind otherwise -xlinka
        CleanupGrabbed();
        if (_grabbed.Count == 0 && _externalMotion == null) return;

        // only the hand's own peer ever releases it, no other peer needs a window
        var owner = OwningUser;
        if (owner != null && !ReferenceEquals(owner, World?.LocalUser)) return;

        var clock = World?.Time;
        if (clock == null) return;

        double now = clock.TotalTime;
        if (_externalMotion != null && _externallyHeld is { IsRemoved: false } external)
            _externalMotion.Sample(now, external.GlobalPosition, external.GlobalRotation);
        for (int i = 0; i < _grabbed.Count; i++)
        {
            var g = _grabbed[i];
            var slot = (g as Component)?.Slot;
            if (slot == null || slot.IsRemoved) continue;

            if (!_holds.TryGetValue(g, out var hold))
            {
                hold = new Hold();
                _holds[g] = hold;
            }
            hold.Motion.Sample(now, slot.GlobalPosition, slot.GlobalRotation);
        }
    }

    // measure and stage on the grabbable BEFORE release so velocity and holder clear go in the same delta batch,
    // velocity first -xlinka
    private void StageReleaseMomentum(IGrabbable target)
    {
        // only Grabbable has the throw tunables and replicated hand-off fields
        // other IGrabbables (spawners, gizmo handles) are never physics bodies -xlinka
        if (target is not Grabbable grabbable || grabbable.IsDestroyed) return;

        float3 linear = float3.Zero;
        float3 angular = float3.Zero;

        var clock = World?.Time;
        if (clock != null && _holds.TryGetValue(target, out var hold))
        {
            var slot = grabbable.Slot;
            if (slot != null && !slot.IsRemoved)
                hold.Motion.Sample(clock.TotalTime, slot.GlobalPosition, slot.GlobalRotation);

            hold.Motion.Evaluate(out linear, out angular);

            if (clock.TotalTime - _scaleAssistedStamp < ScaleAssistMemory)
                angular = float3.Zero;
        }

        grabbable.StageReleaseMomentum(linear, angular);
    }

    private void UpdateScaleReference()
    {
        var partner = _scaleReference;
        if (partner == null)
            return;

        var holder = HolderSlot;
        bool scales = !partner.IsDestroyed && partner.CanScaleHeldObjects;
        if (partner.IsDestroyed || holder == null || partner.HolderSlot == null || (!scales && !partner.CanShareHold))
        {
            EndScaleReference();
            return;
        }

        // carried between both hands the holder sits halfway, so the stretch goes by the hands and not the holders
        bool share = SharesHold(partner);
        if (scales)
        {
            float apart = share ? float3.Distance(Slot.GlobalPosition, partner.Slot.GlobalPosition) / _baseHandDistance
                : HolderDistanceTo(partner) / _baseDistance;
            float factor = ClampScaleFactor(apart);
            partner.HolderSlot.LocalScale.Value = _baseScale * factor;
        }
        if (share)
            ShareHold(partner, partner.HolderSlot);

        partner.NoteScaleAssist();
    }

    private float HolderDistanceTo(Grabber partner)
        => float3.Distance(HolderSlot!.GlobalPosition, partner.HolderSlot!.GlobalPosition);

    // hard limits stop a near-zero base distance launching the object
    // role bounds are the host's per-grab resize limit for this user, pinned bounds forbid it -xlinka
    private float ClampScaleFactor(float factor)
    {
        if (factor < MinScaleFactor) factor = MinScaleFactor;
        if (factor > MaxScaleFactor) factor = MaxScaleFactor;
        if (_gestureMinFactor > 0f && factor < _gestureMinFactor) factor = _gestureMinFactor;
        if (_gestureMaxFactor > 0f && factor > _gestureMaxFactor) factor = _gestureMaxFactor;

        var permissions = World?.DataModelPermissions;
        if (permissions != null && permissions.TryGetScaleBounds(OwningUser, out float min, out float max))
        {
            if (min > 0f && factor < min) factor = min;
            if (max > 0f && factor > max) factor = max;
        }
        return factor;
    }

    private bool RoleScaleIsPinned()
    {
        var permissions = World?.DataModelPermissions;
        if (permissions == null || !permissions.TryGetScaleBounds(OwningUser, out float min, out float max))
            return false;
        return min > 0f && max > 0f && min >= max;
    }

    // also ended when this hand takes over the load it was stretching as the holding hand lets go
    public void EndScaleReference()
    {
        _scaleReference = null;
        _gestureMinFactor = 0f;
        _gestureMaxFactor = 0f;
    }

    // a stretch lives on the holder until release bakes it into the object, the first moment the object's scale has
    // it
    // one field step from the size it would have had to the size it got. a plain hold records nothing -xlinka
    private void RecordScaleUndo(IGrabbable target, Hold? hold)
    {
        // Grabbable records its whole pose incl holder-driven scaling, special grabbables (handles) take this path
        if (target is Grabbable) return;
        if (hold == null) return;
        var slot = (target as Component)?.Slot;
        if (slot == null || slot.IsDestroyed) return;
        var holder = _holderSlot;
        if (holder == null || holder.IsRemoved) return;

        var ratio = holder.LocalScale.Value / hold.HolderScaleAtGrab;
        if (ratio == float3.One) return;
        if (float.IsNaN(ratio.x) || float.IsNaN(ratio.y) || float.IsNaN(ratio.z)
            || float.IsInfinity(ratio.x) || float.IsInfinity(ratio.y) || float.IsInfinity(ratio.z))
            return;

        var after = slot.LocalScale.Value;
        var before = after / ratio;
        InspectorUndo.Record(this, new FieldEditUndoBatch(slot.LocalScale, before, after, UndoLocale.Scale));
    }

    public void ReleaseAll()
    {
        EndScaleReference();
        if (_awaitingDispense)
            _dispenseLetGo = true;
        // Release callbacks can grab another item. Leave those new grips in the hand.
        var released = new List<IGrabbable>(_grabbed);
        int letGo = 0;
        for (int i = released.Count - 1; i >= 0; i--)
        {
            // a part held in place on someone goes back on them, nothing drops it anywhere
            bool inPlace = released[i] is Grabbable { HeldInPlace: true };
            bool let = ReleaseHeld(released[i]);
            if (let)
                letGo++;
            if (!let || inPlace)
                released.RemoveAt(i);
        }
        if (letGo > 0)
            Pulse(TouchHaptics.Light);
        InformOfReleasedObjects(released);
        if (!IsHoldingObjects)
            ResetHolderTransform();
    }

    // after a full release, give each receivable object to the closest receiver that takes it
    // runs on the releasing peer, the receiver's Receive() handles replicated state -xlinka
    private void InformOfReleasedObjects(List<IGrabbable> objects)
    {
        objects.RemoveAll(g => g == null || g is Component { IsDestroyed: true } || g.IsGrabbed || !g.Droppable || g is Grabbable { IsPulled: true });
        if (objects.Count == 0) return;

        var holder = _holderSlot;
        if (holder == null || holder.IsRemoved) return;

        var world = World;
        if (world?.Physics == null) return;

        float3 point = holder.GlobalPosition;
        float radius = ReleaseCheckRadius;

        // garbage sphere guard, NaN/Inf position or absurd radius -xlinka
        if (float.IsNaN(point.x) || float.IsNaN(point.y) || float.IsNaN(point.z)
            || float.IsInfinity(point.x) || float.IsInfinity(point.y) || float.IsInfinity(point.z)
            || float.IsNaN(radius) || float.IsInfinity(radius) || radius >= 100000f)
            return;

        var hits = new List<Slot>();
        // receivers often sit on Trigger colliders, include triggers or the overlap finds nothing -xlinka
        world.Physics.OverlapSphere(point, radius, hits, hitTriggers: true);

        var receivers = new HashSet<IDropReceiver>();
        foreach (var slot in hits)
        {
            var recv = FindReceiverInParents(slot);
            if (recv != null) receivers.Add(recv);
        }
        if (receivers.Count == 0) return;

        foreach (var obj in objects)
        {
            float best = float.MaxValue;
            IDropReceiver? winner = null;
            foreach (var recv in receivers)
            {
                var d = recv.GetReceiveDistance(obj, this);
                if (d.HasValue && d.Value < best) { best = d.Value; winner = recv; }
            }
            winner?.Receive(obj, this);
        }
    }

    private static IDropReceiver? FindReceiverInParents(Slot? slot)
    {
        while (slot != null && !slot.IsRemoved)
        {
            if (slot.IsActive)
            {
                foreach (var recv in slot.GetComponentsImplementing<IDropReceiver>())
                {
                    if (recv is Component c && c.Enabled.Value && !c.IsDestroyed)
                        return recv;
                }
            }
            slot = slot.Parent;
        }
        return null;
    }

    private void ResetHolderTransform()
    {
        // a closing world disposes the holder slots fields before this runs
        if (_holderSlot == null || _holderSlot.IsRemoved || _holderSlot.LocalPosition.IsDisposed) return;

        _holderSlot.LocalPosition.Value = float3.Zero;
        _holderSlot.LocalRotation.Value = floatQ.Identity;
        _holderSlot.LocalScale.Value = float3.One;
    }

    public override void OnDestroy()
    {
        ReleaseAll();
        base.OnDestroy();
    }

    // release velocity = time-weighted average of pairwise velocities, pairs far from the window median binned
    // not the last delta, the press comes with a hand jerk and a stutter there stalls or launches the bloody thing -xlinka
    private sealed class MotionWindow
    {
        private const int Capacity = 8;
        private const float WindowSeconds = 0.12f;
        private const float MinStep = 1e-5f;

        private readonly double[] _time = new double[Capacity];
        private readonly float3[] _position = new float3[Capacity];
        private readonly floatQ[] _rotation = new floatQ[Capacity];
        private int _count;
        private int _next;

        public void Sample(double time, in float3 position, in floatQ rotation)
        {
            // a release lands in the same frame as that frame's sample, a zero-length pair divides by zero
            if (_count > 0 && time - _time[(_next - 1 + Capacity) % Capacity] < MinStep) return;

            _time[_next] = time;
            _position[_next] = position;
            _rotation[_next] = rotation;
            _next = (_next + 1) % Capacity;
            if (_count < Capacity) _count++;
        }

        public bool Evaluate(out float3 linear, out float3 angular)
        {
            linear = float3.Zero;
            angular = float3.Zero;
            if (_count < 2) return false;

            int oldest = (_next - _count + Capacity) % Capacity;
            double newest = _time[(_next - 1 + Capacity) % Capacity];

            Span<float3> linears = stackalloc float3[Capacity];
            Span<float3> angulars = stackalloc float3[Capacity];
            Span<float> spans = stackalloc float[Capacity];
            int pairs = 0;

            for (int i = 0; i < _count - 1; i++)
            {
                int a = (oldest + i) % Capacity;
                int b = (oldest + i + 1) % Capacity;
                if (newest - _time[a] > WindowSeconds) continue;

                float dt = (float)(_time[b] - _time[a]);
                if (dt < MinStep) continue;

                linears[pairs] = (_position[b] - _position[a]) / dt;
                angulars[pairs] = AngularStep(_rotation[a], _rotation[b], dt);
                spans[pairs] = dt;
                pairs++;
            }

            if (pairs == 0) return false;

            linear = TrimmedAverage(linears, spans, pairs);
            angular = TrimmedAverage(angulars, spans, pairs);
            return true;
        }

        private static float3 TrimmedAverage(Span<float3> values, Span<float> weights, int count)
        {
            if (count == 1) return values[0];

            float3 sum = float3.Zero;
            float total = 0f;

            // under four pairs the median is worthless, take them all
            if (count >= 4)
            {
                float median = MedianMagnitude(values, count);
                // absolute slack so a slow, near-still hold doesn't trim itself to nothing
                float low = median * 0.35f - 0.25f;
                float high = median * 2.5f + 0.25f;

                for (int i = 0; i < count; i++)
                {
                    float magnitude = values[i].Length;
                    if (magnitude < low || magnitude > high) continue;
                    sum += values[i] * weights[i];
                    total += weights[i];
                }
            }

            if (total <= 0f)
            {
                sum = float3.Zero;
                for (int i = 0; i < count; i++)
                {
                    sum += values[i] * weights[i];
                    total += weights[i];
                }
            }

            return total > 0f ? sum / total : float3.Zero;
        }

        private static float MedianMagnitude(Span<float3> values, int count)
        {
            Span<float> magnitudes = stackalloc float[Capacity];
            for (int i = 0; i < count; i++) magnitudes[i] = values[i].Length;

            for (int i = 1; i < count; i++)
            {
                float key = magnitudes[i];
                int j = i - 1;
                while (j >= 0 && magnitudes[j] > key)
                {
                    magnitudes[j + 1] = magnitudes[j];
                    j--;
                }
                magnitudes[j + 1] = key;
            }

            return (count & 1) == 1
                ? magnitudes[count / 2]
                : (magnitudes[count / 2 - 1] + magnitudes[count / 2]) * 0.5f;
        }

        // axis * radians per second, world space
        private static float3 AngularStep(floatQ from, floatQ to, float dt)
        {
            // double cover, without this a small spin one way reads as a nearly full turn the other
            if (floatQ.Dot(from, to) < 0f) to = new floatQ(-to.x, -to.y, -to.z, -to.w);

            var delta = (to * from.Inverse).Normalized;
            float w = delta.w;
            if (w > 1f) w = 1f;
            else if (w < -1f) w = -1f;

            float angle = 2f * MathF.Acos(w);
            var axis = new float3(delta.x, delta.y, delta.z);
            float length = axis.Length;
            if (length < 1e-6f || angle < 1e-6f) return float3.Zero;

            return axis * (angle / (length * dt));
        }
    }
}
