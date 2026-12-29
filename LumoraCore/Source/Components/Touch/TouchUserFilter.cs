// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Touch;

// Usability filter only; permissions still govern synced control writes.
public enum TouchUserFilter
{
    Anyone,

    ActiveUserOnly,

    OwnerOnly,
}

public static class TouchUserFilterExtensions
{
    // unresolvable owner fails closed on OwnerOnly
    public static bool Allows(this TouchUserFilter filter, IWorldElement element, User? user)
    {
        if (user == null || element == null)
            return false;

        switch (filter)
        {
            case TouchUserFilter.Anyone:
                return true;

            case TouchUserFilter.ActiveUserOnly:
                {
                    var wearer = ResolveSlot(element)?.ActiveUserRoot?.ActiveUser;
                    return wearer == null || wearer == user;
                }

            case TouchUserFilter.OwnerOnly:
                {
                    var owner = ResolveOwner(element);
                    return owner != null && owner == user;
                }

            default:
                return false;
        }
    }

    private static Slot? ResolveSlot(IWorldElement element)
        => element switch
        {
            Slot slot => slot,
            Component component => component.Slot,
            _ => null,
        };

    // the RefID byte is the ownership record, host authors in the authority byte, each client in its own byte
    // no stored owner ref, a client could rewrite it. host content resolves to the user minted in the authority byte
    public static User? ResolveOwner(IWorldElement element)
    {
        var world = element.World;
        if (world == null)
            return null;

        byte ownerByte = element.ReferenceID.GetUserByte();
        foreach (var user in world.GetAllUsers())
        {
            if (user == null || user.IsDestroyed)
                continue;
            if (user.HoldsByte(ownerByte) || user.ReferenceID.GetUserByte() == ownerByte)
                return user;
        }
        return null;
    }
}
