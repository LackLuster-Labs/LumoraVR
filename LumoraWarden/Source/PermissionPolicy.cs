// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Warden;

// keyed by durable identity. AccountKey wins when both sides have one cos it survives a machine change. MachineKey is
// the always there fallback
public sealed class PermissionAssignment
{
    public string? MachineKey;
    public string? AccountKey;
    public string? RoleName;
}

// scale bounds inactive at zero or less
public sealed class PermissionRoleCap
{
    public string? RoleName;
    public PermissionToggle Spawn;
    public PermissionToggle SaveCopy;
    public PermissionToggle Export;
    public PermissionToggle ToolUse;
    public PermissionToggle Touch;
    public PermissionToggle Script;
    public float MinScale;
    public float MaxScale;

    // a feature missing here is Inherit
    public readonly Dictionary<PermissionFeature, PermissionToggle> Features = new();

    // loudest voice as the audio enums index plus one, zero inherits. the gate never sees the audio enum
    public int VoiceCeiling;

    // tool type names this role may pick up, null takes whatever Use tools allows
    public string[]? Tools;
}

// one entry of the hosts role order. Id is the identifier saves, the wire and scripts carry, Label only what screens show
public sealed class PermissionRoleSlot
{
    public string? Id;
    public string? Label;
    public string? ActsLike;
}

public sealed class PermissionPolicy
{
    // role for a joiner with no assignment. empty falls back to the modes per access class default which is never wider
    public string? DefaultJoinerRole;

    public readonly List<PermissionAssignment> Assignments = new();

    public readonly List<PermissionRoleCap> Caps = new();

    // highest first. empty keeps the built-in order, a built-in left out still comes back in its usual place
    public readonly List<PermissionRoleSlot> Roles = new();
}
