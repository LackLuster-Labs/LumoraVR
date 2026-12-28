// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Warden;

// engine supplies only the id bit layout, so no engine type crosses the boundary -xlinka
public interface IPermissionIdSpace
{
    bool IsNull(ulong id);

    // authority minted ids are never user owned, thats what freezes world content
    bool IsAuthority(ulong id);

    byte OwnerByte(ulong id);

    // real per-user allocation byte, not authority, local or reserved
    bool IsValidOwnerByte(byte ownerByte);

    // own byte registry add, the key is the new elements id which identifies the minter
    bool TryGetElementId(object? key, out ulong id);
}

// nothing here is trusted from a client. ids and allocation bytes are host assigned, IsHost is cross-checked against
// the world's authority flag
public interface IPermissionActor
{
    ulong Id { get; }

    // byte this user mints ids in, 0 until the host's value syncs
    byte AllocationByte { get; }

    // a second byte, the hosts own allocations while frozen apart from the authority byte world content uses
    // or a byte a joiner had earlier in the session so its things stay theirs. host assigned like AllocationByte, 0
    // when theres none, so a client cant name one
    byte ItemAllocationByte => 0;

    // for denial logging, falls back to the id when there's no name yet
    string? DisplayName { get; }

    bool IsHost { get; }

    // user root's slot. null before the body is built
    IPermissionTarget? RootElement { get; }

    // Use host-kept durable identities for persisted roles and denial history. MachineKey comes from the handshake; AccountKey requires proof and remains useful across machine changes. - xlinka
    string? MachineKey { get; }

    string? AccountKey { get; }

    // world carried script, authority authored, acts for no user. can change the worlds own content and nothing else,
    // every mode. false for every user
    bool IsWorldContent => false;

    IPermissionTarget? ScriptHome => null;

    // true when a running graphs nodes are wholly this users, under their root, minted by them, untouched by anyone else since
    bool IsOwnGraphOf(IPermissionActor user) => false;

    // a graph a persons game made a node of, read off the allocation bytes. false for a graph wholly the worlds
    bool IsPersonMade => false;

    // the person holding the byte of the first such node while they are here, else null
    IPermissionActor? Maker => null;

    // from the users own record, only written by that machine so `other` cant forge it
    bool AllowsEditsBy(IPermissionActor other) => false;
}

public interface IPermissionCopyProtection
{
    bool BlocksSaveCopy { get; }

    bool BlocksExport { get; }

    // "account:<id>", "machine:<hash>" or "world" host only. copies keep it so copying never makes the copier the
    // owner
    // null = no owner, the ids byte decides
    string? OwnerKey => null;
}

// members are facts only, decisions live in PermissionEngine
public interface IPermissionTarget
{
    ulong Id { get; }

    PermissionTargetKind PermissionKind { get; }

    // local-only allocation space, never replicated
    bool IsLocalElement { get; }

    // mid-construction or mid-decode, a write to it is engine plumbing
    bool IsInitializing { get; }

    // a components slot, a sync elements or workers parent. null where the chain stops
    IPermissionTarget? OwnershipParent { get; }

    // grab flippable, moves when an object is parented under a hand so it can grant interaction, never destruction -xlinka
    IPermissionActor? StructuralOwner { get; }

    bool IsUnderActorRoot(IPermissionActor actor);

    // holding puts it under the actor's root without making it the actor's
    bool IsCarriedBy(IPermissionActor actor) => false;

    // nearest object or avatar root at or above both, below any user root. null when none
    IPermissionTarget? SharedObjectRoot(IPermissionTarget other) => null;

    bool IsWearerMachinery => false;

    // the members that set a slots place in the tree, parent and sibling order
    bool IsSlotPlacement => false;

    bool IsUiState => false;

    // a member the world hands people to work, a controls value, a press or graph target, a players state. only read
    // on the host for StrictWorldWrites
    bool IsOperable => false;

    // a value the host keeps for everyone off the session, an orbs user count. its components own pass on the host
    // writing it is upkeep on what the world or the host made, whoever holds it
    bool IsHostKept => false;

    bool IsInside(IPermissionTarget other) => false;

    // in the keepers own object, its slot or below it without crossing another object root or a body, and the keeper
    // itself on nobodys body
    bool IsOwnPartOf(IPermissionTarget keeper) => false;

    bool IsFreeToRemove => false;

    // world made and given to a user on spawn, sits on their body and stays the worlds
    bool IsWorldGiven => false;

    // nearest copy protection marker at or above or null. only read on the copy path, an explicit user action, so the
    // walk never hits a per write path
    IPermissionCopyProtection? CopyProtection { get; }

    // for denial logging only
    string HierarchyPath { get; }
}

// implemented by the grabbable and by its slot, a grab writes to both
public interface IPermissionGrabSurface
{
    bool AllowsGrab { get; }

    // authored grab restrictions, also checked against the sender on the authority
    bool AllowsGrabBy(IPermissionActor actor) => AllowsGrab;

    // false = this actor may hold it but the grab moves nothing, so pose and parent writes from them aren't grab traffic
    bool AllowsCarryBy(IPermissionActor actor) => true;

    bool AllowsSteal { get; }

    // on the authority its always the pre-batch holder, validation runs before any batch record decodes
    IPermissionActor? CurrentHolder { get; }

    IPermissionActor? Placer => null;

    GrabWriteKind ClassifyGrabWrite(IPermissionTarget? member);
}

// all host authoritative. a client can't make its world claim authority, the flag comes from who actually runs the session
public interface IPermissionWorldFacts
{
    bool IsAuthority { get; }

    // a world still starting up or already torn down isn't gated
    bool IsRunning { get; }

    bool IsDisposed { get; }

    IPermissionActor? LocalActor { get; }

    // own byte registration = allowed. own byte add on a host owned per element collection = denied
    IPermissionTarget? SlotRegistry { get; }

    // a grab is several records in one batch all validated before any applies so holder ref still reads pre-grab
    // without this a legit pickup is refused, ffs. false when no batch is being validated -xlinka
    bool BatchClaimsGrab(IPermissionGrabSurface surface, IPermissionActor actor);

    // for requests that name what they remove only by key. null when there's none
    IPermissionTarget? FindTarget(ulong id) => null;
}

// Rules run before role policy and the Social/Event floor; Allow bypasses that floor. Register only trusted rules. Abstain defers to built-in policy. - xlinka
public interface IPermissionRule
{
    // actor is RESOLVED, request.Actor else the ambient scope else the local actor, rules dont redo the resolution order
    PermissionResult Evaluate(in PermissionRequest request, IPermissionActor actor, out string? reason);
}
