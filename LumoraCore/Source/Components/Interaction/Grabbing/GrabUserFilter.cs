// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Interaction;

// usability gate not security, the permission gate still decides whether grab writes land
public enum GrabUserFilter
{
    Anyone,

    WearerWhenWorn,

    WearerOnly,

    NotWearer,
}

public static class GrabUserFilterExtensions
{
    public static bool Allows(this GrabUserFilter filter, Slot? slot, User? user)
    {
        if (filter == GrabUserFilter.Anyone)
            return true;
        if (slot == null || user == null)
            return false;
        var wearer = slot.ActiveUserRoot?.ActiveUser;
        return filter switch
        {
            GrabUserFilter.WearerWhenWorn => wearer == null || ReferenceEquals(wearer, user),
            GrabUserFilter.WearerOnly => wearer != null && ReferenceEquals(wearer, user),
            GrabUserFilter.NotWearer => wearer == null || !ReferenceEquals(wearer, user),
            _ => false,
        };
    }
}
