// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Avatar;

namespace Lumora.Core.Components.Touch;

[ComponentCategory("Interaction/Touch")]
public class SeatTouchTrigger : TouchControl, ISeatTrigger
{
    // falls back to a seat on this slot
    public readonly SyncRef<Seat> TargetSeat;

    public readonly Sync<bool> AllowSit;

    // touch stands a seated user back up
    public readonly Sync<bool> AllowRelease;

    public readonly Sync<bool> IsHovering;

    public SeatTouchTrigger()
    {
        TargetSeat = new SyncRef<Seat>(this);
        AllowSit = new Sync<bool>(this, true);
        AllowRelease = new Sync<bool>(this, true);
        IsHovering = new Sync<bool>(this, false);

        // sitting gets the heavier pulse, bigger commitment than a button press
        ContactHaptics.Value = TouchHaptics.Strong;
    }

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

    // Seat.TrySit refuses any user but the caller's, so this runs on the toucher's peer
    // only writes the toucher's rig, nothing for the authority to arbitrate
    public override bool RunsOnToucher => true;

    protected override string? PointerLabel
    {
        get
        {
            var seat = Seat;
            if (seat == null)
                return base.PointerLabel;
            return (seat.IsLocalUserSeated ? TouchLocale.StandUp : AvatarLocale.Sit).Resolve();
        }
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

        // leading edge only, a hand resting on the seat back would sit and stand every frame -xlinka
        if (contact.Contact != TouchPhase.Begin)
            return;

        var user = contact.User;
        var seat = Seat;
        if (user == null || seat == null)
            return;

        if (seat.IsLocalUserSeated)
        {
            if (AllowRelease.Value && seat.Release())
                PulseContact(in contact);
            return;
        }

        if (seat.IsOccupied)
            return;

        if (AllowSit.Value && seat.TrySit(user))
            PulseContact(in contact);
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
}
