// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components;
using Lumora.Core.Security;

namespace Lumora.Core.Packages;

// THE GATE FOR PACKAGES
// a package leaves the game for good, so this is tighter than saving a copy: every part has to be the exporters own and
// being host is no pass. the export rule still runs in full underneath -xlinka
public static class PackageRights
{
    // world update thread. Pending = a protection is still being checked, ask again in a moment
    public static SealVerdict Judge(Slot? slot, out string? reason)
    {
        reason = null;
        var world = slot?.World;
        if (slot == null || slot.IsDestroyed || world == null || slot.IsRootSlot || slot.IsLocalElement)
            return Refuse(PackageLocale.NothingThere.Resolve(), out reason);
        var me = world.LocalUser;
        var account = ItemSeals.AccountOf(me);
        if (me == null || string.IsNullOrEmpty(account) || !string.Equals(account, SealCloud.SignedInAccount, StringComparison.Ordinal))
            return Refuse(PackageLocale.SignIn.Resolve(), out reason);
        if (slot.ActiveUserRoot?.ActiveUser is { } wearer && !ReferenceEquals(wearer, me))
            return Refuse(PackageLocale.SomeoneInside.Resolve(), out reason);

        var parts = new HashSet<Slot>();
        slot.GenerateHierarchy(parts);
        foreach (var part in parts)
        {
            if (OwnParts.IsBody(part))
                return Refuse(PackageLocale.SomeoneInside.Resolve(), out reason);
        }

        var verdict = JudgeSeals(slot, account!, out reason);
        if (verdict == SealVerdict.Refused)
            return verdict;
        // a pending seal is refused in there too, that one is a wait and not a no
        if (verdict == SealVerdict.Allowed && !ItemProtection.AllowsExport(slot, me, out var refusal))
        {
            // the engines own reasons are for the log
            bool raw = refusal == null || refusal.StartsWith("role ", StringComparison.Ordinal) || refusal.StartsWith("this object is marked", StringComparison.Ordinal);
            return Refuse(raw ? PackageLocale.Marked.Resolve() : refusal!, out reason);
        }

        for (var at = slot.Parent; at != null && !at.IsRootSlot && !OwnParts.IsBody(at); at = at.Parent)
        {
            if (MarkRefuses(at, me, account!, out var marked))
                return Refuse(marked!, out reason);
        }
        foreach (var part in parts)
        {
            if (!part.IsLocalElement && (MarkRefuses(part, me, account!, out var no) || NotMine(part, me, out no)))
                return Refuse(no!, out reason);
        }
        // what it draws with can sit anywhere in the world and goes in the file too
        foreach (var asset in slot.CollectAssetDependencies())
        {
            if (asset.Slot is not { IsDestroyed: false } home || parts.Contains(home))
                continue;
            if (MarkRefuses(home, me, account!, out var no) || SomeoneElses(home, me, out no))
                return Refuse(no!, out reason);
            // a market item a holder spawned is in their bytes, its parts are still the creator's
            if (ItemSeals.LicensedOver(home, account) is { } held)
                return Refuse(ProtectionLocale.By(ItemSeals.NameOf(world, held.Owner)).Resolve(), out reason);
        }
        return verdict;
    }

    private static SealVerdict JudgeSeals(Slot slot, string account, out string? reason)
    {
        reason = null;
        var verdict = SealVerdict.Allowed;
        var seals = new List<AvatarProtection>();
        ItemSeals.Covering(slot, seals);
        foreach (var seal in seals)
        {
            if (!seal.IsOwnedBy(account))
                return Refuse(ProtectionLocale.By(ItemSeals.NameOf(slot.World, seal.Owner)).Resolve(), out reason);
            if (seal.State == SealState.Broken)
                return Refuse(ProtectionLocale.BrokenText.Resolve(), out reason);
            if (seal.State != SealState.Verified)
            {
                verdict = SealVerdict.Pending;
                reason = ProtectionLocale.CheckingText.Resolve();
            }
        }
        return verdict;
    }

    private static bool MarkRefuses(Slot at, User me, string account, out string? reason)
    {
        reason = null;
        if (at.GetComponent<PackageMark>() is { IsDestroyed: false } mark && !string.IsNullOrEmpty(mark.Maker.Value) && !mark.IsMadeBy(account))
        {
            var name = string.IsNullOrWhiteSpace(mark.MakerName.Value) ? ItemSeals.NameOf(at.World, mark.Maker.Value) : mark.MakerName.Value;
            reason = PackageLocale.MadeBy(name).Resolve();
        }
        else if (at.GetComponent<ItemProtection>() is { IsDestroyed: false, BlocksExport: true } marker
            && !(marker.OwnerKey is { } key ? Lumora.Warden.PermissionEngine.IsKeyOf(me, key) : Holds(at, me)))
        {
            reason = PackageLocale.Marked.Resolve();
        }
        return reason != null;
    }

    private static bool Holds(Slot part, User me)
    {
        byte owner = part.ReferenceID.GetUserByte();
        return RefIDConstants.IsValidUserByte(owner) ? me.HoldsByte(owner) : part.World.IsAuthority && ReferenceEquals(part.World.LocalUser, me);
    }

    private static bool NotMine(Slot part, User me, out string? reason)
    {
        reason = null;
        if (Holds(part, me))
            return false;
        if (!SomeoneElses(part, me, out reason))
            reason = PackageLocale.WorldPart(part.Name.Value).Resolve();
        return true;
    }

    // brought in by another user, here or gone. what the world itself holds doesnt count
    private static bool SomeoneElses(Slot part, User me, out string? reason)
    {
        reason = null;
        byte owner = part.ReferenceID.GetUserByte();
        if (!RefIDConstants.IsValidUserByte(owner) || me.HoldsByte(owner))
            return false;
        reason = part.World.UserHoldingByte(owner) is { IsDestroyed: false } bringer
            ? PackageLocale.BroughtBy(part.Name.Value, bringer.UserName.Value ?? ProtectionLocale.SomeoneElse.Resolve()).Resolve()
            : PackageLocale.BroughtByGone(part.Name.Value).Resolve();
        return true;
    }

    private static SealVerdict Refuse(string why, out string? reason)
    {
        reason = why;
        return SealVerdict.Refused;
    }
}
