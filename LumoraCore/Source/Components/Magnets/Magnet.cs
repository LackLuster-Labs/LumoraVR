// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Components.Magnets;

// decided only on the releasing peer, outcome replicated, peers searching alike would race over a socket
// hand is gone when the glide lands hence Grabbable.BeginPlacing during the release -xlinka
[ComponentCategory("Interaction/Magnets")]
public class Magnet : Component, ICustomInspectorUI
{
    // extra reach added to a socket's snap distance, item's local scale
    [Quantity(typeof(DistanceKind))]
    public readonly Sync<float> Radius;

    // measure from the visual bounds centre, not the slot origin
    public readonly Sync<bool> UseBoundsCenter;

    // with UseBoundsCenter, whether the bounds centre also lands on the socket. off = search from the centre, slot
    // origin (plus SnapPoint) lands
    public readonly Sync<bool> BoundsCenterLands;

    public readonly SyncFieldList<string> Tags;

    // non-empty = only these sockets, no world scan
    public readonly SyncRefList<MagnetSocket> SocketWhitelist;

    // local point on this object that lands on the socket
    public readonly Sync<float3> SnapPoint;

    // yaw from the socket, keep the object's own up
    public readonly Sync<bool> KeepUpright;

    // shape guides can pull it when no socket takes it
    public readonly Sync<bool> UseGuides;

    // proximity sockets can take it out of the hand mid-carry
    public readonly Sync<bool> AllowAutoAttach;

    // let go against a wall, a door or a table it lies flat on it, +Z out and its own up kept. after sockets and guides,
    // and never on something that moves
    public readonly Sync<bool> UseSurfaces;

    // 10 checks a second while carried, cheap next to what a held object costs and no hand moves far enough in 100 ms
    // to overshoot a sockets reach -xlinka
    private const float AutoAttachInterval = 0.1f;

    // seconds before a magnet with no grabbable above it looks again
    private const float RebindInterval = 0.5f;

    private Grabbable? _grabbable;
    private bool _hooked;
    private bool _carriedLocally;

    private bool _resolvePending;
    private float3 _releasePoint;
    private floatQ _releaseRotation;
    private Slot? _releaseParent;

    private bool _settling;
    private float _settleElapsed;
    private float _settleDuration;
    private Slot? _settleParent;
    private float3 _settleStartPosition;
    private floatQ _settleStartRotation;
    private float3 _settleEndPosition;
    private floatQ _settleEndRotation;
    private bool _settleScale;
    private float3 _settleStartScale;
    private float3 _settleEndScale;

    // holds the grabbable's placing claim from release until the object is down
    private bool _placing;

    private MagnetPlacementUndo? _carryUndo;
    private float _autoAttachTimer;
    private float _rebindTimer;

    private readonly List<MagnetSocket> _candidateScratch = new();

    public Magnet()
    {
        Radius = new Sync<float>(this, 0.05f);
        UseBoundsCenter = new Sync<bool>(this, false);
        BoundsCenterLands = new Sync<bool>(this, true);
        Tags = new SyncFieldList<string>(this);
        SocketWhitelist = new SyncRefList<MagnetSocket>(this);
        SnapPoint = new Sync<float3>(this, float3.Zero);
        KeepUpright = new Sync<bool>(this, false);
        UseGuides = new Sync<bool>(this, true);
        AllowAutoAttach = new Sync<bool>(this, true);
        UseSurfaces = new Sync<bool>(this, false);
    }

    // Radius in world units
    public float WorldRadius => Slot != null ? Slot.LocalScaleToGlobal(System.Math.Max(0f, Radius.Value)) : 0f;

    public float3 LocalSnapPoint
    {
        get
        {
            var slot = Slot;
            if (slot == null || slot.IsDestroyed)
                return SnapPoint.Value;
            if (!UseBoundsCenter.Value)
                return SnapPoint.Value;
            if (!SlotBoundsHelper.TryComputeWorldBounds(slot, out var bounds))
                return SnapPoint.Value;
            return slot.GlobalPointToLocal(bounds.Center) + SnapPoint.Value;
        }
    }

    // local point that lands on a socket's origin
    public float3 LocalLandingPoint => UseBoundsCenter.Value && !BoundsCenterLands.Value ? SnapPoint.Value : LocalSnapPoint;

    public float3 WorldSnapPoint
    {
        get
        {
            var slot = Slot;
            if (slot == null || slot.IsDestroyed)
                return float3.Zero;
            return slot.LocalPointToGlobal(LocalSnapPoint);
        }
    }

    public MagnetSocket? AttachedSocket
    {
        get
        {
            var socket = Slot?.Parent?.GetComponent<MagnetSocket>();
            return socket != null && ReferenceEquals(socket.CurrentItem, this) ? socket : null;
        }
    }

    public Grabbable? Carrier => _grabbable;

    // true when this magnet is on the grabbed slot itself, not a child
    public bool IsOnCarriedRoot => _grabbable == null || ReferenceEquals(_grabbable.Slot, Slot);

    // true while the settle glide plays on this machine
    public bool IsSettling => _settling;

    public override void OnStart()
    {
        base.OnStart();
        BindCarrier(0f);
    }

    public override void OnDisabled()
    {
        base.OnDisabled();
        FinalizeInterruptedSettle();
    }

    public override void OnDestroy()
    {
        FinalizeInterruptedSettle();
        EndPlacingClaim();
        UnhookCarrier();
        _carryUndo = null;
        base.OnDestroy();
    }

    // settled pose is the only replicated write, on the LAST glide frame, so an early stop must write it
    // or every other peer stays on the drop pose -xlinka
    private void FinalizeInterruptedSettle()
    {
        if (!_settling)
            return;
        _settling = false;
        var slot = Slot;
        if (slot != null && !slot.IsDestroyed && ReferenceEquals(slot.Parent, _settleParent))
            WriteSettledPose();
    }

    public override void OnUpdate(float delta)
    {
        BindCarrier(delta);

        if (_resolvePending)
        {
            _resolvePending = false;
            ResolvePlacement();
        }
        else if (_settling)
        {
            StepSettle(delta);
        }
        else if (_carriedLocally)
        {
            PollAutoAttach(delta);
        }

        // landed or going nowhere, the claim ends in the same update as its last write
        if (_placing && !_resolvePending && !_settling)
            EndPlacingClaim();
    }

    private void EndPlacingClaim()
    {
        if (!_placing)
            return;
        _placing = false;
        if (_grabbable != null && !_grabbable.IsDestroyed)
            _grabbable.EndPlacing();
    }

    // CARRIER BINDING
    // no re-walk while held, the object hangs under the holder slot and a walk finds the hand rigs grabbable -xlinka
    private void BindCarrier(float delta)
    {
        var slot = Slot;
        if (slot == null || slot.IsDestroyed)
            return;

        if (_grabbable != null && !_grabbable.IsDestroyed)
        {
            if (_grabbable.IsGrabbed || _carriedLocally)
                return;
            var carrierSlot = _grabbable.Slot;
            if (carrierSlot != null && !carrierSlot.IsDestroyed
                && (ReferenceEquals(carrierSlot, slot) || slot.IsDescendantOf(carrierSlot)))
                return;
        }

        _rebindTimer -= delta;
        if (_grabbable == null && _rebindTimer > 0f)
            return;
        _rebindTimer = RebindInterval;

        UnhookCarrier();
        var found = OwnParts.Above<Grabbable>(slot);
        if (found == null || found.IsDestroyed)
            return;

        _grabbable = found;
        found.OnLocalGrabbed += HandleGrabbed;
        found.OnLocalReleased += HandleReleased;
        _hooked = true;
    }

    private void UnhookCarrier()
    {
        if (_hooked && _grabbable != null)
        {
            _grabbable.OnLocalGrabbed -= HandleGrabbed;
            _grabbable.OnLocalReleased -= HandleReleased;
        }
        _hooked = false;
        _grabbable = null;
    }

    // GRAB
    private void HandleGrabbed(IGrabbable grabbable)
    {
        var slot = Slot;
        if (slot == null || slot.IsDestroyed || grabbable is not Grabbable carrier)
            return;

        _carriedLocally = true;
        _settling = false;
        _resolvePending = false;
        _placing = false;
        _autoAttachTimer = 0f;

        // the grab already reparented us under the hand, the pre-grab parent only survives in the grabbable's restore ref
        var priorParent = carrier.LastParentRef.Target;
        var socket = priorParent?.GetComponent<MagnetSocket>();
        if (socket != null && !ReferenceEquals(socket.CurrentItem, this) && !ReferenceEquals(socket.Attached.Target, this))
            socket = null;

        BeginCarryUndo(carrier, priorParent, socket);

        if (socket == null)
        {
            // a guide can have reparented it under its own slot, restore to the slot above or
            // a release puts it back on the guide
            if (priorParent?.GetComponent<MagnetGuide>() is { } guide && ReferenceEquals(guide.AttachUnder.Target, priorParent)
                && (priorParent.Parent ?? World?.RootSlot) is { IsDestroyed: false } above)
                carrier.LastParentRef.Target = above;
            return;
        }

        socket.ReleaseItem(this);
        if (!socket.UnparentOnDetach.Value)
            return;

        // or a release with nothing in range restores the socket as parent and the object slides back into it
        var fallback = priorParent?.Parent ?? World?.RootSlot;
        if (fallback != null && !fallback.IsDestroyed)
            carrier.LastParentRef.Target = fallback;
    }

    private void BeginCarryUndo(Grabbable carrier, Slot? priorParent, MagnetSocket? socket)
    {
        var slot = Slot!;
        var reference = priorParent != null && !priorParent.IsDestroyed ? priorParent : World?.RootSlot;
        if (reference == null || reference.IsDestroyed)
        {
            _carryUndo = null;
            return;
        }

        var position = reference.GlobalPointToLocal(slot.GlobalPosition);
        var rotation = reference.GlobalRotation.Inverse * slot.GlobalRotation;
        var scale = reference.GlobalScaleToLocal(slot.GlobalScale);
        _carryUndo = MagnetPlacementUndo.Begin(this, reference, in position, in rotation, in scale, socket, UndoLocale.Move);
        if (_carryUndo != null && ReferenceEquals(carrier.Slot, slot))
            carrier.SuppressMoveUndo();
    }

    // RELEASE
    private void HandleReleased(IGrabbable grabbable)
    {
        var slot = Slot;
        if (slot == null || slot.IsDestroyed || !_carriedLocally)
            return;

        _carriedLocally = false;
        _resolvePending = true;
        _releasePoint = WorldSnapPoint;
        _releaseRotation = slot.GlobalRotation;
        _releaseParent = slot.Parent;
        if (!_placing && grabbable is Grabbable carrier)
            _placing = carrier.BeginPlacing();
    }

    // waits a tick, Grabber.ReleaseAll and HandTool offer to aimed receivers synchronously so magnets go last
    // search pose is captured at release so a physics frame cant drag the object out of its socket -xlinka
    private void ResolvePlacement()
    {
        var slot = Slot;
        if (slot == null || slot.IsDestroyed)
        {
            _carryUndo = null;
            return;
        }

        // still held. own re-grab clears the pending flag first so this is a steal
        // drag and undo step belong to the thiefs machine
        if (_grabbable != null && (_grabbable.IsGrabbed || _grabbable.IsPulled))
        {
            _carryUndo = null;
            return;
        }

        // a receiver took it (reparented, consumed, filed away), leave it
        if (!ReferenceEquals(slot.Parent, _releaseParent))
        {
            FinishCarry(null);
            return;
        }

        var socket = MagnetHelper.FindBestSocket(this, in _releasePoint, in _releaseRotation);
        if (socket != null)
        {
            AttachTo(socket);
            return;
        }

        if (UseGuides.Value
            && MagnetHelper.TryConstrain(World, in _releasePoint, in _releaseRotation, WorldRadius,
                out var guidePosition, out var guideRotation, out var guide)
            && guide != null)
        {
            ApplyGuide(guide, in guidePosition, in guideRotation);
            return;
        }

        if (UseSurfaces.Value && TryFindSurface(out var surfacePosition, out var surfaceRotation))
        {
            LandAt(in surfacePosition, in surfaceRotation, SurfaceSettleTime);
            return;
        }

        FinishCarry(null);
    }

    private const float SurfaceSettleTime = 0.1f;

    private bool TryFindSurface(out float3 position, out floatQ rotation)
    {
        position = default;
        rotation = default;
        var slot = Slot!;
        if (World?.Physics is not { } physics)
            return false;
        float reach = WorldRadius;
        var into = -(_releaseRotation * float3.Forward);
        var skip = new List<Slot>(2) { slot };
        if (World.LocalUser?.Root?.Slot is { } person)
            skip.Add(person);
        // start the ray one reach back, an item pushed into the wall is already behind its face
        var from = _releasePoint - into * reach;
        if (!physics.Raycast(in from, in into, reach * 2f, skip, out var hit) || hit.Slot is not { IsDestroyed: false } wall
            || wall.GetComponentInParents<Grabbable>() != null || wall.GetComponentInParents<RigidBody>() != null || wall.ActiveUserRoot != null)
            return false;
        var normal = hit.Normal.Normalized;
        if (float3.Dot(normal, into) > -0.5f)
            return false;
        var up = _releaseRotation * float3.Up;
        up -= normal * float3.Dot(up, normal);
        if (up.LengthSquared < 1e-6f)
            return false;
        position = hit.Point;
        rotation = floatQ.LookRotation(normal, up.Normalized).Inverse;
        return true;
    }

    // glides onto the socket pose. callable from tools and scripts
    public bool AttachTo(MagnetSocket socket)
    {
        var slot = Slot;
        var socketSlot = socket?.Slot;
        if (slot == null || slot.IsDestroyed || socket == null || socketSlot == null || socketSlot.IsDestroyed)
            return false;
        if (!socket.CanAttach(this, WorldSnapPoint, slot.GlobalRotation, ignorePose: true))
        {
            FinishCarry(null);
            return false;
        }

        slot.SetParent(socketSlot, preserveGlobalTransform: true);
        socket.Claim(this);
        bool resetScale = socket.ResetItemScale.Value;
        socket.ComputeItemPose(this, resetScale ? float3.One : slot.LocalScale.Value, out var endPosition, out var endRotation);
        BeginSettle(in endPosition, in endRotation, socket.SettleTime.Value, resetScale ? float3.One : null);
        FinishCarry(socket);
        return true;
    }

    private void ApplyGuide(MagnetGuide guide, in float3 worldPosition, in floatQ worldRotation)
    {
        var slot = Slot!;

        var parent = guide.AttachUnder.Target;
        if (parent != null && !parent.IsDestroyed
            && !ReferenceEquals(slot.Parent, parent) && !parent.IsDescendantOf(slot))
        {
            slot.SetParent(parent, preserveGlobalTransform: true);
        }

        LandAt(in worldPosition, guide.AlignRotation.Value ? worldRotation : slot.GlobalRotation, guide.SettleTime.Value);
    }

    // the place is the SNAP POINT's, not the origin's, so offset the object by its snap point under the end rotation
    private void LandAt(in float3 worldPosition, in floatQ endWorldRotation, float settleTime)
    {
        var slot = Slot!;
        var offset = endWorldRotation * (slot.GlobalScale * LocalSnapPoint);
        var endWorldPosition = worldPosition - offset;

        var host = slot.Parent;
        float3 endPosition;
        floatQ endRotation;
        if (host == null || host.IsDestroyed)
        {
            endPosition = endWorldPosition;
            endRotation = endWorldRotation;
        }
        else
        {
            endPosition = host.GlobalPointToLocal(endWorldPosition);
            endRotation = host.GlobalRotation.Inverse * endWorldRotation;
        }

        BeginSettle(in endPosition, in endRotation, settleTime);
        FinishCarry(null);
    }

    // SETTLE
    // glide is local through silent setters, only the final pose replicates
    // cant write the final up front, delta encodes the value at flush time, bloody rewind would ship -xlinka
    private void BeginSettle(in float3 endPosition, in floatQ endRotation, float duration, float3? endScale = null)
    {
        var slot = Slot!;
        _settleEndPosition = endPosition;
        _settleEndRotation = endRotation;
        _settleParent = slot.Parent;
        _settleScale = endScale.HasValue;
        _settleEndScale = endScale ?? slot.LocalScale.Value;
        _settleStartScale = slot.LocalScale.Value;

        if (duration <= 0f)
        {
            _settling = false;
            WriteSettledPose();
            return;
        }

        _settleStartPosition = slot.LocalPosition.Value;
        _settleStartRotation = slot.LocalRotation.Value;
        _settleDuration = duration;
        _settleElapsed = 0f;
        _settling = true;
    }

    private void StepSettle(float delta)
    {
        var slot = Slot;
        if (slot == null || slot.IsDestroyed || !ReferenceEquals(slot.Parent, _settleParent))
        {
            _settling = false;
            return;
        }

        _settleElapsed += delta;
        float t = _settleDuration <= 0f ? 1f : System.Math.Clamp(_settleElapsed / _settleDuration, 0f, 1f);
        if (t >= 1f)
        {
            _settling = false;
            WriteSettledPose();
            return;
        }

        float eased = t * t * (3f - 2f * t);
        slot.LocalPosition.SetValueSilently(float3.Lerp(_settleStartPosition, _settleEndPosition, eased), change: true);
        slot.LocalRotation.SetValueSilently(floatQ.Slerp(_settleStartRotation, _settleEndRotation, eased), change: true);
        if (_settleScale)
            slot.LocalScale.SetValueSilently(float3.Lerp(_settleStartScale, _settleEndScale, eased), change: true);
    }

    private void WriteSettledPose()
    {
        var slot = Slot;
        if (slot == null || slot.IsDestroyed)
            return;
        slot.LocalPosition.Value = _settleEndPosition;
        slot.LocalRotation.Value = _settleEndRotation;
        if (_settleScale)
            slot.LocalScale.Value = _settleEndScale;
    }

    // AUTO-ATTACH -xlinka
    private void PollAutoAttach(float delta)
    {
        if (!AllowAutoAttach.Value)
            return;

        _autoAttachTimer -= delta;
        if (_autoAttachTimer > 0f)
            return;
        _autoAttachTimer = AutoAttachInterval;

        var slot = Slot;
        var carrier = _grabbable;
        if (slot == null || slot.IsDestroyed || carrier == null || !carrier.IsGrabbed)
            return;

        var registry = MagnetRegistry.For(World);
        if (registry == null || (SocketWhitelist.Count == 0 && !registry.HasAutoAttachSockets))
            return;

        var point = WorldSnapPoint;
        var rotation = slot.GlobalRotation;
        if (MagnetHelper.CollectSockets(this, in point, in rotation, _candidateScratch, autoAttachOnly: true) == 0)
            return;

        MagnetSocket? best = null;
        float bestDistance = float.MaxValue;
        for (int i = 0; i < _candidateScratch.Count; i++)
        {
            float distance = _candidateScratch[i].DistanceTo(in point);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = _candidateScratch[i];
            }
        }
        if (best == null)
            return;

        // through the Grabber not the Grabbable, also clears the hands hold list
        // release queues the deferred resolve, clearing that flag stops the snap being decided twice
        carrier.Grabber?.Release(carrier);

        _carriedLocally = false;
        _resolvePending = false;
        AttachTo(best);
    }

    private void FinishCarry(MagnetSocket? socket)
    {
        var undo = _carryUndo;
        _carryUndo = null;
        if (undo == null)
            return;

        var slot = Slot;
        if (slot == null || slot.IsDestroyed)
            return;

        var parent = _settling ? _settleParent : slot.Parent;
        var position = _settling ? _settleEndPosition : slot.LocalPosition.Value;
        var rotation = _settling ? _settleEndRotation : slot.LocalRotation.Value;
        InspectorUndo.Record(this, undo.Commit(socket, parent, in position, in rotation, slot.LocalScale.Value));
    }

    public void BuildInspectorBody(UIBuilder ui)
    {
        var socket = AttachedSocket;
        InspectorStats.AddRow(ui, MagnetLocale.AttachedTo,
            socket?.Slot?.SlotName.Value is { } socketName ? socketName : MagnetLocale.Loose);
        InspectorStats.AddRow(ui, MagnetLocale.Carrier,
            _grabbable?.Slot?.SlotName.Value is { } carrierName ? carrierName : MagnetLocale.None);
        InspectorStats.AddRow(ui, MagnetLocale.Reach, MagnetLocale.WorldMetres(WorldRadius));

        var slot = Slot;
        int inRange = 0;
        if (slot != null && !slot.IsDestroyed)
        {
            var point = WorldSnapPoint;
            var rotation = slot.GlobalRotation;
            inRange = MagnetHelper.CollectSockets(this, in point, in rotation, _candidateScratch);
        }
        InspectorStats.AddRow(ui, MagnetLocale.SocketsInRange, inRange.ToString());

        var guideName = MagnetLocale.None;
        if (slot != null && !slot.IsDestroyed && UseGuides.Value
            && MagnetHelper.TryConstrain(World, WorldSnapPoint, slot.GlobalRotation, WorldRadius,
                out _, out _, out var guide) && guide != null)
        {
            guideName = MagnetLocale.GuideOn(guide.GetType().Name, guide.Slot?.SlotName.Value);
        }
        InspectorStats.AddRow(ui, MagnetLocale.NearestGuide, guideName);
        InspectorStats.AddRow(ui, MagnetLocale.State,
            _settling ? MagnetLocale.Settling : _carriedLocally ? MagnetLocale.Carried : MagnetLocale.Idle);
    }
}
