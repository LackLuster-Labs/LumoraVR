// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Security;

// MARKET SEALS
// a market item is sealed to its creator with the listing's id and the Licensed bit. a licence for that listing lets
// its holder wear it, an own licence lets them save it whole too, and with AddParts add parts of the holder's own.
// export and looking inside the creator's parts stay the creator's, the same as any seal. nothing here touches a
// seal without Licensed -xlinka
public static partial class ItemSeals
{
    private enum Let
    {
        No,
        Yes,
        // the licence isn't known yet, the same as a seal still being checked
        Wait,
    }

    private static bool IsMarkedPart(Slot slot) => slot.GetComponent<MarketPart>() is { IsDestroyed: false };

    // where an added part starts, a marked slot or one with its own seal. a seal that takes added parts stops there,
    // so a market accessory put on a market avatar keeps its maker's rules and the avatar keeps its own
    private static bool IsPartRoot(Slot slot, AvatarProtection? except)
        => IsMarkedPart(slot) || (slot.GetComponent<AvatarProtection>() is { IsDestroyed: false, IsSigned: true } own && !ReferenceEquals(own, except));

    // inner sits in a part somebody added to outer
    private static bool InAddedPart(AvatarProtection outer, AvatarProtection inner)
        => outer.AddsParts && outer.Slot is { } at && inner.Slot is { } under && under.IsDescendantOf(at) && !Covers(outer, under, below: false);

    // slot is an added part's root and up is the market item it was put in
    private static bool AddedInto(Slot slot, Slot up)
    {
        if (up.World == null || CountIn(up.World) == 0)
            return false;
        foreach (var seal in In(up.World))
        {
            if (seal.AddsParts && Covers(seal, up, below: false) && !Covers(seal, slot, below: false))
                return true;
        }
        return false;
    }

    private static Let Lets(AvatarProtection seal, Slot slot, string? account, SealRule rule, bool below, bool editing, Slot? placing)
    {
        if (string.IsNullOrEmpty(account))
            return Let.No;
        var hold = MarketLicences.HoldOf(seal.Listing, account);
        if (hold == MarketHold.None)
            return Let.No;
        bool known = hold != MarketHold.Unknown;
        switch (rule)
        {
            case SealRule.Equip:
                return known ? Let.Yes : Let.Wait;
            case SealRule.SaveCopy:
                // the copy has to carry the seal, a part saved on its own would leave it behind
                if (hold == MarketHold.Trial || seal.Slot is not { } at || !IsWithin(at, slot))
                    return Let.No;
                return known ? Let.Yes : Let.Wait;
            case SealRule.Inspect when editing:
                // from outside in only as an added part, never into a trial. a move marks it first, see MarkAdding
                if (placing != null && !Covers(seal, placing, below: false))
                    return seal.AddsParts && hold != MarketHold.Trial ? Let.Yes : Let.No;
                // putting it on changes the creator's parts under the wearer, so that much goes for whoever wears it
                // deleting gives nothing away either. the inspector and tools ask without editing and stay refused
                return below || WornBy(slot, account!) ? Let.Yes : Let.No;
            default:
                return Let.No;
        }
    }

    // under the account's own user root, worn, being put on or held
    private static bool WornBy(Slot slot, string account)
        => slot.ActiveUserRoot?.ActiveUser is { IsDestroyed: false } wearer
           && string.Equals(AccountOf(wearer), account, StringComparison.Ordinal);

    // the avatar going on leaves the wrapper its seal sat on, it carries its own copy of that seal by then
    private static bool HolderTakesSealed(AvatarProtection seal, Slot placed, string? account)
    {
        if (!seal.IsLicensed || seal.State == SealState.Broken || placed.GetComponent<AvatarProtection>() is not { IsSigned: true } copy
            || !string.Equals(copy.Owner, seal.Owner, StringComparison.Ordinal)
            || !string.Equals(copy.ItemId.Value, seal.ItemId.Value, StringComparison.Ordinal)
            || !string.Equals(copy.Signature.Value, seal.Signature.Value, StringComparison.Ordinal))
            return false;
        return !string.IsNullOrEmpty(account) && MarketLicences.HoldOf(seal.Listing, account) != MarketHold.None;
    }

    // an own holder's world save or file keeps it, and an unanswered check never makes it vanish
    private static bool HolderKeeps(AvatarProtection seal, string? account)
        => seal.IsLicensed && !string.IsNullOrEmpty(account)
           && MarketLicences.HoldOf(seal.Listing, account) is MarketHold.Own or MarketHold.Unknown;

    // ADDED PARTS

    // the market item placed would go into from outside that takes added parts and isn't account's own
    private static AvatarProtection? AddingInto(Slot placed, Slot newParent, string? account)
    {
        foreach (var seal in In(placed.World))
        {
            if (seal.IsDestroyed || !seal.IsSigned || !seal.AddsParts || seal.State == SealState.Broken || seal.IsOwnedBy(account))
                continue;
            if (Covers(seal, newParent, below: false) && !Covers(seal, placed, below: false))
                return seal;
        }
        return null;
    }

    // a holder's own thing going into a market item that takes added parts gets its mark before any gate looks, so the
    // item's protection stops at it. a trial takes nothing, engine work and anything marked already pass -xlinka
    public static void MarkAdding(Slot placed, Slot newParent, string? account)
    {
        var world = placed?.World;
        if (placed == null || newParent == null || world == null || string.IsNullOrEmpty(account) || CountIn(world) == 0
            || Lumora.Warden.PermissionEngine.InSystemBypass || placed.IsLocalElement || IsUserRootSlot(placed)
            || !HasProtectionInParents(newParent) || IsPartRoot(placed, null))
            return;
        var into = AddingInto(placed, newParent, account);
        if (into == null || MarketLicences.HoldOf(into.Listing, account) is not (MarketHold.Own or MarketHold.Unknown))
            return;
        try
        {
            placed.AttachComponent<MarketPart>(runOnAttachBehavior: false).Write(account!);
            LumoraLogger.Log($"Market: '{placed.Name.Value}' goes into '{into.Slot?.Name.Value}' as {account}'s own part");
        }
        catch (UnauthorizedAccessException ex)
        {
            LumoraLogger.Log($"Market: '{placed.Name.Value}' couldn't be marked as an added part: {ex.Message}");
        }
    }

    // a mark on something already inside a market item would let the creator's parts out
    public static bool RefusesPartMark(Slot slot, string? account)
    {
        var world = slot?.World;
        if (slot == null || world == null || CountIn(world) == 0)
            return false;
        foreach (var seal in In(world))
        {
            if (!seal.IsDestroyed && seal.IsSigned && seal.IsLicensed && !seal.IsOwnedBy(account) && Covers(seal, slot, below: false, unmarked: slot))
                return true;
        }
        return false;
    }

    // a market seal over slot, slot's own included, that account doesn't own. what a package of something else draws
    // with from inside a market item is still the creator's
    public static AvatarProtection? LicensedOver(Slot? slot, string? account)
    {
        var world = slot?.World;
        if (slot == null || world == null || CountIn(world) == 0)
            return null;
        foreach (var seal in In(world))
        {
            if (!seal.IsDestroyed && seal.IsSigned && seal.IsLicensed && !seal.IsOwnedBy(account) && Covers(seal, slot, below: false))
                return seal;
        }
        return null;
    }
}
