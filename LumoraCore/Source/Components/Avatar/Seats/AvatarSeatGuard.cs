// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Avatar;

// Only usable while worn and shown by animation; entering from another seat also requires FromSeat. Hiding or removing an occupied seat releases its user locally at the exit.
[ComponentCategory("Users/Avatar")]
public sealed class AvatarSeatGuard : Component, IAvatarAnchorUserFilter
{
    // may be taken straight from another seat
    public readonly Sync<bool> FromSeat = new();

    private UserRoot? _wearer;
    private Slot? _avatar, _exit;
    private float3? _exitAt;

    public bool CanAnchor(User user)
    {
        if (Slot is not { IsActive: true, IsDestroyed: false } || Slot.ActiveUserRoot is not { IsDestroyed: false })
            return false;
        if (FromSeat.Value || user.Root?.Slot is not { IsDestroyed: false } root)
            return true;
        bool seatedHere = ReferenceEquals(root.Parent, Slot.GetComponent<Seat>()?.SeatSpace.Target ?? Slot);
        return seatedHere || root.GetComponent<LocomotionController>()?.SeatHoldsCharacter != true;
    }

    public override void OnAwake()
    {
        base.OnAwake();
        _wearer = Slot.ActiveUserRoot;
        Slot.ActiveChanged += OnActiveChanged;
        Slot.ActiveUserRootChanged += OnWearerChanged;
        Slot.OnPrepareDestroy += OnGoing;
        Watch();
    }

    public override void OnStart()
    {
        base.OnStart();
        Watch();
    }

    public override void OnDestroy()
    {
        Slot.ActiveChanged -= OnActiveChanged;
        Slot.ActiveUserRootChanged -= OnWearerChanged;
        Slot.OnPrepareDestroy -= OnGoing;
        if (_avatar != null)
            _avatar.OnPrepareDestroy -= OnGoing;
        if (_exit != null)
            _exit.OnPrepareDestroy -= OnGoing;
        _avatar = _exit = null;
        base.OnDestroy();
    }

    // watches the parent avatar and the seat's exit for removal
    private void Watch()
    {
        var avatar = OwnParts.Above<AvatarForm>(Slot)?.Slot;
        if (ReferenceEquals(avatar, Slot))
            avatar = null;
        if (!ReferenceEquals(avatar, _avatar))
        {
            if (_avatar != null)
                _avatar.OnPrepareDestroy -= OnGoing;
            _avatar = avatar;
            if (_avatar != null)
                _avatar.OnPrepareDestroy += OnGoing;
        }
        var exit = Slot.GetComponent<Seat>()?.RestoreReference.Target;
        if (ReferenceEquals(exit, Slot) || ReferenceEquals(exit, _avatar))
            exit = null;
        if (!ReferenceEquals(exit, _exit))
        {
            if (_exit != null)
                _exit.OnPrepareDestroy -= OnGoing;
            _exit = exit;
            _exitAt = null;
            if (_exit != null)
                _exit.OnPrepareDestroy += OnGoing;
        }
    }

    // a removed avatar is torn down top first on the removing machine and bottom first everywhere else, brilliant, so
    // the exit can be gone before the seat. keep its last position -xlinka
    private void OnGoing(Slot slot)
    {
        if (ReferenceEquals(slot, _exit))
        {
            _exitAt = slot.GlobalPosition;
            return;
        }
        StandUpNow();
    }

    // stand up before anything under the avatar is removed, at the exit if its still there else its last position
    // else on the wearers floor under the seat
    private void StandUpNow()
    {
        // use the seat's own flag, a slot being destroyed no longer reports who's seated
        if (World?.LocalUser is not { } local || Slot.GetComponent<Seat>() is not { IsDestroyed: false, IsLocalUserSeated: true } seat
            || local.Root is not { IsDestroyed: false } root)
            return;
        var exit = seat.RestoreReference.Target;
        bool standing = exit is { IsDestroyed: false };
        float3 under = Slot.GlobalPosition;
        if (_wearer?.Slot is { } floor)
        {
            var local3 = floor.GlobalPointToLocal(under);
            under = floor.LocalPointToGlobal(new float3(local3.x, 0f, local3.z));
        }
        var at = _exitAt ?? under;
        seat.Release();
        if (standing)
            return;
        // teleport the character body too or its next step puts the root back at the seat
        if (seat.RestoreNode.Value == UserRoot.UserNode.Root && root.Slot.GetComponent<CharacterController>() is { } body)
            body.Teleport(at);
        else
            root.SetGlobalPosition(seat.RestoreNode.Value, at);
    }

    private void OnActiveChanged(Slot slot)
    {
        if (!slot.IsActive)
            StandUp();
    }

    private void OnWearerChanged(Slot slot)
    {
        Watch();
        var wearer = Slot.ActiveUserRoot;
        if (ReferenceEquals(wearer, _wearer))
            return;
        bool had = _wearer != null;
        _wearer = wearer;
        if (had)
            StandUp();
    }

    // deferred until the change finishes propagating through the slots under this one
    private void StandUp()
    {
        if (World?.LocalUser is not { } local)
            return;
        var seat = Slot.GetComponent<Seat>();
        if (seat == null || seat.IsDestroyed || !ReferenceEquals(seat.OccupyingUser, local))
            return;
        World.RunSynchronously(() =>
        {
            if (!seat.IsDestroyed && !CanAnchor(local))
                seat.Release();
        });
    }
}
