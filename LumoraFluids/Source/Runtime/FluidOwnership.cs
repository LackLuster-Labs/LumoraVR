// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;

namespace Lumora.Fluids;

public static class FluidOwnership
{
    public static bool IsSimulatedHere(Slot? slot)
    {
        if (slot == null || slot.IsDestroyed)
            return false;
        var world = slot.World;
        if (world == null)
            return false;
        if (slot.IsLocalElement)
            return true;
        // structural check, the allocation byte lags behind at join
        if (slot.ActiveUserRoot != null)
            return slot.IsUnderLocalUser;
        return world.IsAuthority;
    }

    public static bool IsSimulatedHere(Component? component) => component != null && !component.IsDestroyed && IsSimulatedHere(component.Slot);

    // user whose machine simulates the slot, null for world content which the authority simulates
    public static User? OwnerOf(Slot? slot) => slot?.ActiveUserRoot?.ActiveUser;

    // FluidPerson trusted only when this is the wearer, an editor with consent could attach a forged one
    public static bool MintedBy(IWorldElement? element, User? user)
        => element != null && user != null && element.ReferenceID.GetUserByte() == user.AllocationID.Value;
}
