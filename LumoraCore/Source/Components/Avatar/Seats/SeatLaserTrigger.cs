// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Avatar;

// Adds a RayTarget if missing. Seating always goes through Seat.TrySit/Release.
[ComponentCategory("Users/Avatar")]
public class SeatLaserTrigger : Component, ISeatTrigger
{
    // falls back to a Seat on this slot
    public readonly SyncRef<Seat> TargetSeat;

    public readonly Sync<bool> AllowSit;

    public readonly Sync<bool> AllowRelease;

    public SeatLaserTrigger()
    {
        TargetSeat = new SyncRef<Seat>(this);
        AllowSit = new Sync<bool>(this, true);
        AllowRelease = new Sync<bool>(this, true);
    }

    private RayTarget _rayTarget = null!;

    public Seat? Seat
    {
        get
        {
            var seat = TargetSeat.Target;
            if (seat != null && !seat.IsDestroyed)
                return seat;
            seat = Slot?.GetComponent<Seat>();
            return seat != null && !seat.IsDestroyed ? seat : null;
        }
    }

    // default interface members only work through the interface, bloody C#, so name it on the class
    public IAvatarAnchor? Anchor => Seat;

    public override void OnStart()
    {
        base.OnStart();
        BindRayTarget();
    }

    public override void OnUpdate(float delta)
    {
        base.OnUpdate(delta);

        // the ray target may arrive after this component so retry binding - xlinka
        if (_rayTarget == null || _rayTarget.IsDestroyed)
            BindRayTarget();
    }

    private void BindRayTarget()
    {
        if (Slot == null || Slot.IsDestroyed)
            return;

        var target = Slot.GetComponent<RayTarget>();
        if (target == null)
        {
            // only the owner may add it, a denied write during the join ownership lag retries next update
            target = Slot.AttachComponent<RayTarget>();
            target.HoverRadius.Value = 0.25f;
        }

        if (ReferenceEquals(target, _rayTarget))
            return;

        if (_rayTarget != null && !_rayTarget.IsDestroyed)
        {
            _rayTarget.Activated -= OnActivated;
            _rayTarget.HoverEntered -= OnHoverEntered;
            _rayTarget.HoverExited -= OnHoverExited;
        }

        _rayTarget = target;
        _rayTarget.Activated += OnActivated;
        _rayTarget.HoverEntered += OnHoverEntered;
        _rayTarget.HoverExited += OnHoverExited;
    }

    // only highlight when this user can actually sit, a taken seat that glows invites a press that does nothing
    private void OnHoverEntered()
    {
        var anchor = Anchor;
        if (anchor == null)
            return;
        var localUser = World?.LocalUser;
        anchor.Highlight = localUser != null
            && (anchor.AnchoredUser == localUser ? AllowRelease.Value : AllowSit.Value && anchor.CanAnchor(localUser));
    }

    private void OnHoverExited()
    {
        var anchor = Anchor;
        if (anchor != null)
            anchor.Highlight = false;
    }

    // against the anchor not the chair so the same trigger drives any anchor -xlinka
    private void OnActivated(float3 point)
    {
        var anchor = Anchor;
        if (anchor == null)
            return;

        var localUser = World?.LocalUser;
        if (localUser == null)
            return;

        if (anchor.AnchoredUser == localUser)
        {
            if (AllowRelease.Value)
                anchor.Release();
            return;
        }

        if (anchor.IsOccupied)
            return;

        if (AllowSit.Value)
            anchor.Anchor(localUser);
    }

    bool ISeatTrigger.TrySit(User user)
    {
        var seat = Seat;
        return seat != null && seat.TrySit(user);
    }

    bool ISeatTrigger.Release()
    {
        var seat = Seat;
        return seat != null && seat.Release();
    }

    public override void OnDestroy()
    {
        // highlight is local anchor state so clear it or a removed trigger leaves a chair stuck glowing
        var anchor = Anchor;
        if (anchor != null)
            anchor.Highlight = false;

        if (_rayTarget != null && !_rayTarget.IsDestroyed)
        {
            _rayTarget.HoverEntered -= OnHoverEntered;
            _rayTarget.HoverExited -= OnHoverExited;
            _rayTarget.Activated -= OnActivated;
        }
        _rayTarget = null!;
        base.OnDestroy();
    }
}
