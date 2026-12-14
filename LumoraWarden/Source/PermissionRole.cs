// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Warden;

public sealed class PermissionRole
{
    public string Name { get; }
    public PermissionAction AllowedOwnActions { get; set; }
    public PermissionAction AllowedForeignActions { get; set; }

    // built-in role a host made one acts like, its editing reach, arrival class and which modes offer it
    // a built-in acts like itself
    public PermissionRole ActsLike { get; internal set; }

    // host given name, empty keeps the built-in label
    public string Label { get; internal set; } = string.Empty;

    // place in the hosts order, higher outranks lower and the host outranks everyone
    public int Rank { get; internal set; }

    public bool IsCustom => !ReferenceEquals(ActsLike, this);

    public PermissionRole(string name, PermissionAction allowedOwnActions, PermissionAction allowedForeignActions)
    {
        Name = string.IsNullOrWhiteSpace(name) ? "Unnamed" : name;
        AllowedOwnActions = allowedOwnActions;
        AllowedForeignActions = allowedForeignActions;
        ActsLike = this;
    }

    public bool Allows(PermissionAction action, bool ownsTarget)
    {
        var allowed = ownsTarget ? AllowedOwnActions : AllowedForeignActions;
        return (allowed & action) == action;
    }

    public override string ToString() => Name;
}
