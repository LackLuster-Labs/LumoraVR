// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;
using Lumora.Core.Physics;

namespace Lumora.Core.Components.Interaction;

// its slot sits under the hands holder slot where the item should be, so a turn, a stretch or a push along
// the beam works like on any held item and the simulating machine reads the target from it. made and removed
// by the hand owners machine - xlinka
[ComponentCategory("Hidden")]
public sealed class GripPull : Component
{
    public const string SlotName = "Pull";

    public readonly SyncRef<Grabbable> Item = new();

    // grab point in the items local space
    public readonly Sync<float3> Point = new();

    internal readonly GripFeed Feed = new();

    private Grabbable? _known;
    private Grabber? _hand;
    private ulong _seenLate;
    private bool _allowed = true;
    private bool _ended;
    private double _askedAt = double.NegativeInfinity;

    public Grabber? Hand
    {
        get
        {
            if (_hand is { IsDestroyed: false })
                return _hand;
            return _hand = Slot?.Parent?.Parent?.GetComponent<Grabber>();
        }
    }

    public User? Puller => Hand?.OwningUser is { IsDestroyed: false } user ? user : null;

    // true for the holder, or for a hand whose user may take the item
    public bool Counts
    {
        get
        {
            if (IsDestroyed || _ended || Slot is not { IsDestroyed: false } || Item.Target is not { IsDestroyed: false } item || Hand is not { IsDestroyed: false } hand)
                return false;
            if (ReferenceEquals(item.GrabberRef.Target, hand))
                return true;
            var user = hand.OwningUser;
            if (user == null || user.IsDestroyed || World is not { } world)
                return false;
            double now = world.Time.TotalTime;
            if (now - _askedAt > 0.5)
            {
                _askedAt = now;
                _allowed = item.LetsJoin(user);
            }
            return _allowed;
        }
    }

    internal static GripPull Make(Slot holder, Grabbable item, in float3 at)
    {
        // made as part of the hand rig, so it also works for the host in a world where nobody may edit
        using var rig = holder.World?.EnterHostRigScope(holder);
        var slot = holder.AddSlot(SlotName);
        slot.GlobalPosition = item.Slot.GlobalPosition;
        slot.GlobalRotation = item.Slot.GlobalRotation;
        slot.GlobalScale = item.Slot.GlobalScale;
        var pull = slot.AttachComponent<GripPull>();
        pull.Point.Value = item.Slot.GlobalPointToLocal(at);
        pull.Item.Target = item;
        pull.Join();
        return pull;
    }

    public override void OnAwake()
    {
        base.OnAwake();
        Item.OnTargetChange += OnItemChanged;
    }

    public override void OnStart()
    {
        base.OnStart();
        Join();
    }

    public override void OnDestroy()
    {
        Item.OnTargetChange -= OnItemChanged;
        Leave();
        base.OnDestroy();
    }

    // every machine ends the pull together with the hold. the slot is destroyed a moment later and
    // would count as a helping hand until then
    internal void End()
    {
        if (_ended)
            return;
        _ended = true;
        Leave();
        if (Slot is { IsDestroyed: false } slot && Hand is { } hand && ReferenceEquals(hand.OwningUser, World?.LocalUser))
            slot.Destroy();
    }

    private void Leave()
    {
        var item = _known;
        _known = null;
        item?.PullGone(this);
    }

    private void OnItemChanged(SyncRef<Grabbable> _) => Join();

    private void Join()
    {
        var item = IsDestroyed || _ended ? null : Item.Target;
        if (ReferenceEquals(item, _known))
            return;
        _known?.PullGone(this);
        _known = item;
        item?.PullCame(this);
    }

    // fallback for the late update, a background world doesnt get one
    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);
        if (World is not { } world)
            return;
        if (Hand is { IsDestroyed: false } hand && ReferenceEquals(hand.OwningUser, world.LocalUser) && !hand.Lists(Item.Target))
        {
            End();
            return;
        }
        // a normal grab took over, nothing left to pull on
        if (Item.Target is { IsGrabbed: true, HeldWithPhysics.Value: false } taken && Hand is { } own && !ReferenceEquals(taken.Grabber, own)
            && ReferenceEquals(own.OwningUser, world.LocalUser))
        {
            own.NotifyStolen(taken);
            End();
            return;
        }
        if (world.Time.UpdateIndex > _seenLate + 2)
            See(world);
    }

    public override void OnLateUpdate(float delta)
    {
        base.OnLateUpdate(delta);
        if (World is not { } world)
            return;
        _seenLate = world.Time.UpdateIndex;
        See(world);
    }

    private void See(World world)
    {
        double now = world.Time.TotalTime;
        Feed.Sample(now, Slot.GlobalPosition, Slot.GlobalRotation, world.Physics.StepRest);
        var root = Hand?.Slot?.ActiveUserRoot?.Slot;
        var at = root?.GlobalPosition ?? float3.Zero;
        double gap = now - _rodeAt;
        if (gap <= 1e-5)
            return;
        var speed = root != null && gap < 0.25 ? (at - _rodeFrom) / (float)gap : float3.Zero;
        // walking stops dead so it doesnt count, only speed above WalksAt is a ride. one fast frame alone is a teleport
        float quick = MathF.Min(speed.Length, _lastRide.Length);
        Ride = float3.Dot(speed, _lastRide) > 0f ? speed * System.Math.Clamp((quick - WalksAt) / WalksAt, 0f, 1f) : float3.Zero;
        _lastRide = speed;
        _rodeFrom = at;
        _rodeAt = now;
    }

    private const float WalksAt = 6f;
    private float3 _rodeFrom;
    private float3 _lastRide;
    private double _rodeAt = double.NegativeInfinity;

    // velocity of whatever the user rides in, metres per second
    internal float3 Ride { get; private set; }

    internal bool Spots(out float3 spot, out float3 hand)
    {
        spot = hand = float3.Zero;
        if (Item.Target is not { IsDestroyed: false, Slot: { IsDestroyed: false } thing } || Slot is not { IsDestroyed: false } own)
            return false;
        spot = thing.LocalPointToGlobal(Point.Value);
        hand = own.LocalPointToGlobal(Point.Value);
        return true;
    }
}
