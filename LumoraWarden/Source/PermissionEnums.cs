// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Warden;

[Flags]
public enum PermissionAction : ulong
{
    None = 0,
    Read = 1UL << 0,
    Write = 1UL << 1,
    Create = 1UL << 2,
    Destroy = 1UL << 3,
    ReferenceWrite = 1UL << 4,
    CollectionEnumerate = 1UL << 5,
    CollectionAdd = 1UL << 6,
    CollectionInsert = 1UL << 7,
    CollectionSet = 1UL << 8,
    CollectionRemove = 1UL << 9,
    CollectionClear = 1UL << 10,
    CollectionResize = 1UL << 11,
    Replicate = 1UL << 12,
    Serialize = 1UL << 13,
    ConfigurePermissions = 1UL << 14,

    // deliberately not part of Mutation, neither changes the world so the Social/Event freeze doesnt apply
    // gated by ownership, copy toggles and the protection marker. split cos a host can allow copy and never export -xlinka
    SaveCopy = 1UL << 15,
    Export = 1UL << 16,

    CollectionMutation = CollectionAdd | CollectionInsert | CollectionSet | CollectionRemove | CollectionClear | CollectionResize,
    Mutation = Write | Create | Destroy | ReferenceWrite | CollectionMutation,
    Copy = SaveCopy | Export,
    All = ulong.MaxValue
}

// Inherit = unset toggle takes the compiled role cap, never wider than the default, so a half filled or corrupt
// config lands conservative -xlinka
public enum PermissionToggle
{
    Inherit,
    Deny,
    Grant
}

public enum PermissionDomain
{
    Spawn,
    SaveCopy,
    Export,
    ToolUse,
    Touch,

    // user authored only, the worlds own scripts are world content and skip this
    Script
}

// per role switches past the domains. saved and sent by name so the order is free, a new one needs its compiled
// default per built-in role in PermissionEngine or every role reads it as off -xlinka
public enum PermissionFeature
{
    // done to someone else, checked on the host against the asker
    Kick,
    Ban,
    Silence,
    Respawn,
    AssignRoles,
    SeeRoles,

    JumpToUser,
    SwapAvatar,
    // things that arent theirs, own stuff always comes along
    Grab,

    Walk,
    Fly,
    Teleport,
    Noclip,
    GrabWorld,

    CameraFirstPerson,
    CameraThirdPerson,
    CameraGroup,
    CameraStationary,
    CameraManual,
    FrameOthers,

    // a screen cast into the session, the host drops the picture of a role without it
    ShareScreen
}

public enum PermissionSurface
{
    Unknown,
    Field,
    SyncElement,
    Array,
    List,
    Dictionary,
    Bag,
    ReplicatedDictionary,
    Worker,
    Slot,
    Component,
    User
}

public enum PermissionResult
{
    Abstain,
    Allow,
    Deny
}

// Append only: host configuration saves and replicates ordinals. Group is not currently assigned by classification. - xlinka
public enum PermissionAccessClass
{
    Anonymous,
    Visitor,
    Contact,
    Host,
    Group
}

// Classification order must prefer the most specific kind when a target matches several. - xlinka
public enum PermissionTargetKind
{
    Other,
    Slot,
    Component,
    SyncElement,
    Worker
}

// first refusal a control in use hit, for the note its user sees
public enum ControlRefusal
{
    None,

    // reached another user's body or held item
    Person,

    // the user's role may not use things in this world
    Touch,

    // anything else, what it changes isnt the users or its makers to change here
    Edit
}

public enum GrabWriteKind
{
    // not grab protocol, falls through to the ownership/role check
    None,
    // grab bookkeeping other than the holder, like where to put the object back
    GrabState,
    // the holder ref, where a steal would show up
    HolderRef,
    // reparent or pose of the held object
    Transform
}
