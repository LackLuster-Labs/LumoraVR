// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core;

// grant one driver per target using the same reference arbitration on every peer; retry denied links each update
// driven fields emit no deltas, so authority values resend on release once per sync cycle - xlinka
public class LinkManager
{
    // releases arrive on the data-model thread while sync drains them; both need this lock - xlinka
    private readonly object _lock = new();
    private readonly List<ILinkable> _releasedDrives = new();

    // refused requests waiting for a retry. network decode can set a link's value off the data-model thread, so this
    // list is locked too
    private readonly object _pendingLock = new();
    private readonly List<ILinkRef> _pendingLinks = new();

    // Contended = another granted drive holds the target, Forbidden = the link's author can't write it at all. only
    // Contended is worth waiting on -xlinka
    private enum GrantResult { Granted, Contended, Forbidden }

    // authority only, granted links in a users byte, rechecked when that users rights change. under _pendingLock
    private readonly HashSet<ILinkRef> _userGrants = new();
    private bool _recheckScheduled;

    public World World { get; private set; }

    public LinkManager(World world)
    {
        World = world;
    }

    // grants right away if the target is free, else parks it and retries once per update until it wins or the link moves on
    public void RequestLink(ILinkRef link)
    {
        if (link == null || link.IsDestroyed)
            return;

        // forbidden links park like contended ones and get cleared on the next GrantLinks not here, this runs while
        // the links own ref is resolving -xlinka
        if (TryGrant(link) == GrantResult.Granted)
        {
            CancelLink(link);
            return;
        }

        lock (_pendingLock)
        {
            if (!_pendingLinks.Contains(link))
                _pendingLinks.Add(link);
        }
    }

    public void CancelLink(ILinkRef link)
    {
        if (link == null)
            return;

        lock (_pendingLock)
        {
            _pendingLinks.Remove(link);
        }
    }

    // retries every refused request once per world update, before component updates, so a link that won this frame is
    // active by the time its owner reads IsLinkValid
    public void GrantLinks()
    {
        List<ILinkRef> snapshot;
        lock (_pendingLock)
        {
            if (_pendingLinks.Count == 0)
                return;
            snapshot = new List<ILinkRef>(_pendingLinks);
        }

        List<ILinkRef>? settled = null;
        foreach (var link in snapshot)
        {
            // dead, cleared or granted, no longer pending
            if (link.IsDestroyed || link.Target == null)
            {
                (settled ??= new List<ILinkRef>()).Add(link);
                continue;
            }

            var result = TryGrant(link);
            if (result == GrantResult.Contended)
                continue;

            // only the authority can forbid a claim. Clear its reference in system scope so a frozen world
            // cannot reject the cleanup and let the stale claim take ownership later - xlinka
            if (result == GrantResult.Forbidden)
            {
                using (World.DataModelPermissions?.EnterSystemBypass())
                    link.ReleaseLink();
            }

            (settled ??= new List<ILinkRef>()).Add(link);
        }

        if (settled == null)
            return;

        lock (_pendingLock)
        {
            foreach (var link in settled)
                _pendingLinks.Remove(link);
        }
    }

    // one granted driver per element. a non-driving link (hook) can take over anything
    // a repeat request for a held target is a no-op success -xlinka
    private GrantResult TryGrant(ILinkRef link)
    {
        var target = link.Target;
        if (target == null || target.IsDestroyed)
            return GrantResult.Contended;

        if (!AuthorMayLink(link, target))
            return GrantResult.Forbidden;

        var holder = target.DirectLink;
        if (holder != null && ReferenceEquals(holder, link))
        {
            // already holding it. re-linking would look like a driver change to the target, fire a released-drive
            // re-broadcast and invalidate the field for fuck all -xlinka
            if (link.WasLinkGranted)
                return GrantResult.Granted;
        }
        else if (holder != null)
        {
            // a yielding holder only shows something on this machine, any real drive takes the field off it
            if (link.IsDriving && holder.IsDriving && holder.WasLinkGranted && holder is not IYieldingLink)
                return GrantResult.Contended;

            // release through the target dont overwrite, that fires the re-broadcast or peers keep the last value
            // then take the grant back or WasLinkGranted stays true. the displaced links reference stays as authored -xlinka
            target.ReleaseLink(holder);
            holder.RevokeLink();
        }

        target.Link(link);
        link.GrantLink();

        if (World?.IsAuthority == true && (RefIDConstants.IsValidUserByte(link.ReferenceID.GetUserByte())
            || (link.ReferenceID.GetUserByte() == RefIDConstants.AUTHORITY_BYTE && LeansOnConsent(link, target))))
        {
            lock (_pendingLock)
                _userGrants.Add(link);
        }
        return GrantResult.Granted;
    }

    // re-judged after any change to roles, config or presence, batched to the next update
    // forbidden grant is cleared as the system, or it keeps writing as the authority -xlinka
    public void ScheduleGrantRecheck()
    {
        var world = World;
        if (world == null || !world.IsAuthority)
            return;
        lock (_pendingLock)
        {
            if (_recheckScheduled || _userGrants.Count == 0)
                return;
            _recheckScheduled = true;
        }
        world.RunSynchronously(RecheckGrants);
    }

    private void RecheckGrants()
    {
        List<ILinkRef> snapshot;
        lock (_pendingLock)
        {
            _recheckScheduled = false;
            snapshot = new List<ILinkRef>(_userGrants);
        }

        foreach (var link in snapshot)
        {
            var target = link.Target;
            bool gone = link.IsDestroyed || !link.WasLinkGranted || target == null || target.IsDestroyed;
            if (!gone && AuthorMayLink(link, target!))
                continue;

            if (!gone)
            {
                using (World.DataModelPermissions?.EnterSystemBypass())
                    link.ReleaseLink();
            }
            lock (_pendingLock)
                _userGrants.Remove(link);
        }
    }

    // drives write as the authority and hooks sit on every set, so the author has to pass the remote-write check or
    // it launders
    // author = owner of the minted byte. authority and local links are self-owned, an ownerless user byte fails
    // authority only since peers cant see every role. refusal reaches peers as the cleared ref -xlinka
    private bool AuthorMayLink(ILinkRef link, ILinkable target)
    {
        var world = World;
        if (world == null || !world.IsAuthority)
            return true;

        byte authorByte = link.ReferenceID.GetUserByte();
        if (authorByte == RefIDConstants.AUTHORITY_BYTE)
            return AuthorityMayReach(link, target);
        if (!RefIDConstants.IsValidUserByte(authorByte))
            return true;

        foreach (var user in world.GetAllUsers())
        {
            if (user.HoldsByte(authorByte))
                return !FrozenWorldRefuses(user, target) && (OwnWiring(link, target) || MayWrite(user, target));
        }
        return false;
    }

    // a drive is part of the worlds shape. in a frozen world, or from someone who may not build, one a guest made
    // lands only on what that guest made or on their own body, never on world content even inside a prop they hold.
    // the host makes the worlds own drives and user record members are judged by MayWrite -xlinka
    private bool FrozenWorldRefuses(User? user, ILinkable target)
    {
        if (World?.DataModelPermissions is not { Enabled: true } permissions || user == null || user.IsHost
            || !permissions.FreezesWireFor(user))
            return false;
        var slot = ObjectBoundary.SlotOf(target as IWorldElement);
        if (slot == null || user.HoldsByte(slot.ReferenceID.GetUserByte()))
            return false;
        Lumora.Warden.IPermissionTarget gateSlot = slot;
        return !ReferenceEquals(slot.ActiveUser, user) || gateSlot.IsCarriedBy(user);
    }

    // link inside the held or worn object it drives is the object working, not its author reaching into the user
    // nearest object root holds both, never body machinery. without this rechecks rip drivers off a held panel -xlinka
    private static bool OwnWiring(ILinkRef link, ILinkable target)
    {
        if (link is not IWorldElement linkElement || target is not IWorldElement targetElement)
            return false;
        if (ObjectBoundary.SharedRoot(linkElement, targetElement) is not { ActiveUserRoot: not null })
            return false;
        Lumora.Warden.IPermissionTarget gateTarget = targetElement;
        return !gateTarget.IsWearerMachinery;
    }

    // authority byte holds world content and host-made items and you cant tell them apart. neither reaches into a
    // user
    // except links part of that user like worn avatar drivers or items let in, or with consent to the host -xlinka
    private bool AuthorityMayReach(ILinkRef link, ILinkable target)
    {
        if (!ReachesPerson(link, target, out var person, out var targetSlot))
            return true;
        // the host has no self-consent record. Its own graphs must still be able to drive its own body - xlinka
        if (ReferenceEquals(person, World?.LocalUser))
            return true;
        return Networking.Session.SessionEditConsent.Allows(person, World?.LocalUser);
    }

    private static bool ReachesPerson(ILinkRef link, ILinkable target, out User? person, out Slot? targetSlot)
    {
        targetSlot = ObjectBoundary.SlotOf(target as IWorldElement);
        person = targetSlot?.ActiveUserRoot?.ActiveUser;
        if (person == null || person.IsDestroyed || targetSlot == null)
            return false;
        if (ReferenceEquals(ObjectBoundary.SlotOf(link as IWorldElement)?.ActiveUserRoot?.ActiveUser, person))
            return false;
        Lumora.Warden.IPermissionTarget held = targetSlot;
        return !(targetSlot.ReferenceID.IsAuthorityID && held.IsCarriedBy(person));
    }

    private static bool LeansOnConsent(ILinkRef link, ILinkable target) => ReachesPerson(link, target, out _, out _);

    private bool MayWrite(User? user, ILinkable target)
    {
        // host-only and config-locked members refuse all user writes whatever the owner
        // ownership would pass a link since a users own record carries its allocation byte -xlinka
        if (target is ConflictingSyncElement { IsHostOnly: true } or SyncElement { IsConfigLocked: true })
            return false;

        var permissions = World?.DataModelPermissions;
        if (permissions == null)
            return true;

        Lumora.Warden.IPermissionTarget gateTarget = target;
        var request = new DataModelPermissionRequest(
            World,
            user,
            target,
            gateTarget.OwnershipParent,
            target,
            target is IField ? DataModelPermissionSurface.Field : DataModelPermissionSurface.SyncElement,
            DataModelPermissionAction.Write | DataModelPermissionAction.Replicate,
            isNetwork: true);
        // no refusal count here, grant recheck runs this on every live link. only the inbound claim counts
        // and ValidateLinkWrite reports that once
        return permissions.Allows(request);
    }

    // reject claims on another granted driver before queueing unless this batch retargets that holder away
    // queued forged claims could take over on release; teardown requires the credited writer except for local drives - xlinka
    public MessageValidity ValidateLinkWrite(ILinkRef link, in RefID claimed, User? sender, List<ValidationGroup.Rule> rules)
    {
        var world = World;
        if (world == null || !world.IsAuthority || link == null || link.IsDestroyed)
            return MessageValidity.Valid;

        var current = link.Target;

        if (link.WasLinkGranted && link.IsDriving && current != null
            && ReferenceEquals(current.DirectLink, link)
            && claimed != current.ReferenceID)
        {
            var grantee = link.GrantedTo;
            if (grantee != null && !grantee.IsDestroyed && !ReferenceEquals(grantee, sender))
            {
                return MessageValidity.Conflict;
            }
        }

        if (claimed.IsNull)
            return MessageValidity.Valid;

        // claim on an unminted id would be granted unjudged when the id appears. only the senders own creations can
        // be
        // claimed ahead of time, judged again at grant -xlinka
        var claimedElement = world.ReferenceController?.GetObjectOrNull(in claimed);
        if (claimedElement == null)
        {
            return sender != null && claimed.GetUserByte() == sender.AllocationID.Value
                && world.ReferenceController?.BelowScriptFence(claimed) != false
                ? MessageValidity.Valid
                : MessageValidity.Conflict;
        }

        if (claimedElement is not ILinkable target || target.IsDestroyed)
            return MessageValidity.Valid;

        // the links author has to be allowed to write the target, drive or hook. see AuthorMayLink
        if (FrozenWorldRefuses(sender, target) || (!OwnWiring(link, target) && !MayWrite(sender, target)))
        {
            return MessageValidity.Conflict;
        }

        if (!link.IsDriving)
            return MessageValidity.Valid;

        var holder = target.DirectLink;
        if (holder == null || ReferenceEquals(holder, link) || !holder.WasLinkGranted || !holder.IsDriving || holder is IYieldingLink)
            return MessageValidity.Valid;

        var contested = claimed;
        rules.Add(new ValidationGroup.Rule(
            holder.ReferenceID,
            mustExist: true,
            customValidation: r => new RefID(r.ReadUInt64()) != contested));

        return MessageValidity.Valid;
    }

    // a granted driving link was just released. authority only and only for elements that replicate,
    // local allocation ones never leave this machine
    public void DriveReleased(ILinkable linkable)
    {
        if (World == null || !World.IsAuthority || linkable == null)
            return;

        if (linkable.ReferenceID.IsLocalID)
            return;

        lock (_lock)
        {
            _releasedDrives.Add(linkable);
        }
    }

    // only live sync elements whose drive really went away. clears the list after
    public void GetReleasedDrives(List<Networking.Sync.SyncElement> released)
    {
        if (!World.IsAuthority)
            throw new InvalidOperationException("Only the authority handles released drives");

        lock (_lock)
        {
            foreach (var d in _releasedDrives)
            {
                // filtering on SyncElement also drops hook-only linkables, which never replicate -xlinka
                if (d is Networking.Sync.SyncElement se && !d.IsDriven && !se.IsDisposed)
                {
                    released.Add(se);
                }
            }
            _releasedDrives.Clear();
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _releasedDrives.Clear();
        }
        lock (_pendingLock)
        {
            _pendingLinks.Clear();
        }
        World = null!;
    }
}
