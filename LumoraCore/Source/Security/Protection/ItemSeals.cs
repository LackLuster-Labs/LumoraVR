// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Net;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using Lumora.Core.Components;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Localization;
using Lumora.Core.Networking.Session;
using Lumora.Core.Persistence;
using Lumora.Nexus.Cloud.Cdn;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Security;

// checks the acting account, host included, and a seal covers ancestors and descendants
// both walks stop at user roots so a body seal never reaches held items - xlinka
public static partial class ItemSeals
{
    private sealed class Registry
    {
        public readonly List<AvatarProtection> Seals = new();
        public readonly Dictionary<Slot, int> Slots = new(ReferenceEqualityComparer.Instance);
    }

    private static readonly ConditionalWeakTable<World, Registry> Registries = new();

    // seals waiting on unfetched keys recheck when services return, not at backoff end
    static ItemSeals()
    {
        Connectivity.StatusChanged += online =>
        {
            if (!online)
                return;
            foreach (var (world, _) in Registries)
            {
                if (world.IsDisposed)
                    continue;
                world.RunSynchronously(() =>
                {
                    foreach (var seal in In(world))
                        seal.RetryIfWaiting();
                });
            }
        };
    }

    // REGISTRY

    internal static void Register(AvatarProtection seal)
    {
        var world = seal.World;
        if (world == null)
            return;
        var registry = Registries.GetValue(world, static _ => new Registry());
        lock (registry)
        {
            if (!registry.Seals.Contains(seal))
            {
                registry.Seals.Add(seal);
                if (seal.Slot is { } slot)
                {
                    registry.Slots.TryGetValue(slot, out int count);
                    registry.Slots[slot] = count + 1;
                }
            }
        }
    }

    internal static void Unregister(AvatarProtection seal)
    {
        var world = seal.World;
        if (world == null || !Registries.TryGetValue(world, out var registry))
            return;
        lock (registry)
        {
            if (registry.Seals.Remove(seal) && seal.Slot is { } slot && registry.Slots.TryGetValue(slot, out int count))
            {
                if (count == 1)
                    registry.Slots.Remove(slot);
                else
                    registry.Slots[slot] = count - 1;
            }
        }
    }

    public static int CountIn(World? world)
    {
        if (world == null || !Registries.TryGetValue(world, out var registry))
            return 0;
        lock (registry)
            return registry.Seals.Count;
    }

    // returns a copy, safe to walk while seals register and unregister
    public static List<AvatarProtection> In(World? world)
    {
        if (world == null || !Registries.TryGetValue(world, out var registry))
            return new List<AvatarProtection>();
        lock (registry)
            return new List<AvatarProtection>(registry.Seals);
    }

    // WHAT COVERS WHAT

    private static bool IsUserRootSlot(Slot slot) => slot.GetComponent<UserRoot>() != null;

    public static bool IsWithin(Slot slot, Slot root) => ReferenceEquals(slot, root) || slot.IsDescendantOf(root);

    public static bool Covers(AvatarProtection seal, Slot slot) => Covers(seal, slot, below: true);

    // a seal that takes added parts stops where one starts. unmarked = a slot that doesn't count as a start, for
    // asking whether a mark may go on it
    private static bool Covers(AvatarProtection seal, Slot slot, bool below, Slot? unmarked = null)
    {
        var at = seal.Slot;
        if (seal.IsDestroyed || !seal.IsSigned || at == null || at.IsDestroyed || slot == null)
            return false;
        if (ReferenceEquals(at, slot))
            return true;
        for (var up = at.Parent; below && up != null; up = up.Parent)
        {
            if (ReferenceEquals(up, slot))
                return true;
            if (IsUserRootSlot(up))
                break;
        }
        // a user root below the seal is a user sitting on the object, never part of it -xlinka
        if (IsUserRootSlot(slot))
            return false;
        bool parts = seal.AddsParts;
        bool added = parts && !ReferenceEquals(slot, unmarked) && IsPartRoot(slot, seal);
        for (var up = slot.Parent; up != null; up = up.Parent)
        {
            if (IsUserRootSlot(up))
                return false;
            if (ReferenceEquals(up, at))
                return !added;
            if (parts && !added && !ReferenceEquals(up, unmarked) && IsPartRoot(up, seal))
                added = true;
        }
        return false;
    }

    public static void Covering(Slot? slot, List<AvatarProtection> into)
    {
        if (slot == null || slot.IsDestroyed || CountIn(slot.World) == 0)
            return;
        foreach (var seal in In(slot.World))
        {
            if (Covers(seal, slot))
                into.Add(seal);
        }
    }

    public static bool IsCovered(Slot? slot)
    {
        var found = new List<AvatarProtection>();
        Covering(slot, found);
        return found.Count > 0;
    }

    public static AvatarProtection? SealOf(Slot? slot)
    {
        bool added = false;
        for (var at = slot; at != null && !at.IsRootSlot; at = at.Parent)
        {
            if (IsUserRootSlot(at))
                return null;
            if (at.GetComponent<AvatarProtection>() is { IsDestroyed: false, IsSigned: true } seal && !(added && seal.AddsParts) && !IsIntruder(seal))
                return seal;
            added |= IsPartRoot(at, null);
        }
        return null;
    }

    // slot to remove when a seals object has to go, its avatar or else the seals slot
    // a part somebody added to a market item goes on its own, the item it sits in stays
    public static Slot ProtectedRootOf(Slot sealSlot)
    {
        for (var at = sealSlot; at != null && !at.IsRootSlot; at = at.Parent)
        {
            if (IsUserRootSlot(at))
                break;
            if (at.GetComponent<AvatarForm>() != null || IsMarkedPart(at) || (at.Parent is { } up && AddedInto(at, up)))
                return at;
        }
        return sealSlot;
    }

    public static Slot? ObjectRootOf(Slot? slot)
    {
        Slot? nearest = null;
        Slot? top = null;
        for (var at = slot; at != null && !at.IsRootSlot; at = at.Parent)
        {
            if (IsUserRootSlot(at))
                return nearest;
            if (at.GetComponent<AvatarForm>() != null)
                return at;
            if (Grabber.IsHolderSlot(at.Parent))
                return at;
            if (nearest == null && (at.GetComponent<ObjectRoot>() != null || at.GetComponent<Grabbable>() != null))
                nearest = at;
            top = at;
        }
        return nearest ?? top;
    }

    public static User? BringerOf(Slot? slot)
    {
        var world = slot?.World;
        if (slot == null || world == null)
            return null;
        if (slot.ActiveUserRoot?.ActiveUser is { IsDestroyed: false } wearer)
            return wearer;
        byte owner = slot.ReferenceID.GetUserByte();
        if (RefIDConstants.IsValidUserByte(owner) && world.UserHoldingByte(owner) is { } user)
            return user;
        return world.IsAuthority ? world.LocalUser : null;
    }

    // across owners the first seen protection wins, later conflicts get refused in the gates, stripped on the
    // authority and left out of saves
    // host moves cant make overlaps, attach and copy conflicts still count when the later seal is broken - xlinka

    private static readonly ConditionalWeakTable<AvatarProtection, object> Struck = new();

    public static bool IsIntruder(AvatarProtection? seal)
        => seal?.World is { } world && !seal.IsDestroyed && seal.IsSigned && IsIntruder(seal, In(world), new Dictionary<AvatarProtection, bool>());

    // seals is the registry in the order this machine saw them
    private static bool IsIntruder(AvatarProtection seal, List<AvatarProtection> seals, Dictionary<AvatarProtection, bool> memo)
    {
        if (memo.TryGetValue(seal, out var known))
            return known;
        memo[seal] = false;
        bool intruder = false;
        var at = seal.Slot;
        if (at != null && !at.IsDestroyed && seal.IsSigned)
        {
            bool broken = seal.State == SealState.Broken;
            foreach (var earlier in seals)
            {
                if (ReferenceEquals(earlier, seal))
                    break;
                if (!broken && string.Equals(earlier.Owner, seal.Owner, StringComparison.Ordinal))
                    continue;
                if (InAddedPart(earlier, seal) || InAddedPart(seal, earlier))
                    continue;
                if (Covers(earlier, at, below: true) && !IsIntruder(earlier, seals, memo))
                {
                    intruder = true;
                    break;
                }
            }
        }
        memo[seal] = intruder;
        return intruder;
    }

    public static List<AvatarProtection> Intruders(World? world)
    {
        var found = new List<AvatarProtection>();
        if (world == null || CountIn(world) < 2)
            return found;
        var seals = In(world);
        var memo = new Dictionary<AvatarProtection, bool>();
        foreach (var seal in seals)
        {
            if (!seal.IsDestroyed && seal.IsSigned && IsIntruder(seal, seals, memo))
                found.Add(seal);
        }
        return found;
    }

    // the authority stripping an intruder, not a user removing the object's own protection
    internal static void Strike(AvatarProtection seal)
    {
        lock (Struck)
            Struck.AddOrUpdate(seal, Struck);
    }

    private static bool WasStruck(AvatarProtection seal)
    {
        lock (Struck)
            return Struck.TryGetValue(seal, out _);
    }

    // more than one owner or a broken one, only then is it worth asking which came first
    private static bool Mixed(List<AvatarProtection> covering)
    {
        for (int i = 0; i < covering.Count; i++)
        {
            if (covering[i].State == SealState.Broken || !string.Equals(covering[i].Owner, covering[0].Owner, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    // a move or copy of placed under newParent that would put a second owners Avatar Protection into one chain gives
    // the seal it would run into
    // a body never stacks, user roots end every chain
    public static AvatarProtection? WouldStack(Slot? placed, Slot? newParent)
    {
        var world = placed?.World;
        if (placed == null || newParent == null || world == null || CountIn(world) == 0 || IsUserRootSlot(placed))
            return null;
        // short walk first, most moves land somewhere nothing protects and a big avatars tree is bloody long
        // a seal that takes added parts stops where one starts, so a market accessory with its own seal goes in fine
        List<AvatarProtection>? overs = null;
        bool added = IsPartRoot(placed, null);
        for (var at = newParent; at != null && !at.IsRootSlot; at = at.Parent)
        {
            if (IsUserRootSlot(at))
                break;
            if (at.GetComponent<AvatarProtection>() is { IsDestroyed: false, IsSigned: true } over && !(added && over.AddsParts))
                (overs ??= new List<AvatarProtection>()).Add(over);
            added |= IsPartRoot(at, null);
        }
        if (overs == null)
            return null;
        HashSet<string>? carried = null;
        foreach (var seal in OwnParts.Components<AvatarProtection>(placed))
        {
            if (!seal.IsDestroyed && seal.IsSigned)
                (carried ??= new HashSet<string>(StringComparer.Ordinal)).Add(seal.Owner);
        }
        if (carried == null)
            return null;
        foreach (var over in overs)
        {
            if (carried.Count > 1 || !carried.Contains(over.Owner))
                return over;
        }
        return null;
    }

    // only for a user's own move or copy, same as the parts rule
    public static void TellStacked(World world, AvatarProtection? over)
    {
        var actor = Lumora.Warden.PermissionEngine.CurrentActor;
        if (actor != null && !ReferenceEquals(actor, world.LocalUser))
            return;
        Tell(world, ProtectionLocale.By(NameOf(world, over?.Owner)), ProtectionLocale.FailedAlready);
    }

    // a protection copied or moved onto to, by its owner only, onto the owners own thing with nothing else on it
    public static bool RefusesProtectionCopy(Component? component, Slot? to, string? account)
    {
        if (component is MarketPart)
            return to?.World == null || RefusesPartMark(to, account);
        if (component is not AvatarProtection seal)
            return false;
        if (to?.World is not { } world || !seal.IsSigned || !seal.IsOwnedBy(account))
            return true;
        return !MayProtect(to, world.LocalUser, out _);
    }

    // a save leaves the intruders out so the thing reloads with its own protection only
    public static void LeaveOutIntruders(SaveControl control, Slot root, List<Slot>? also)
    {
        var world = root?.World;
        if (control == null || root == null || world == null || CountIn(world) < 2)
            return;
        List<Component>? leave = null;
        foreach (var seal in Intruders(world))
        {
            if (seal.Slot is not { } at)
                continue;
            if (IsWithin(at, root) || (also != null && also.Exists(other => other != null && IsWithin(at, other))))
                (leave ??= new List<Component>()).Add(seal);
        }
        if (leave != null)
            control.LeaveOutComponents(leave);
    }

    // THE GATE

    // account = caller as verified by the session, empty = guest. broken seal refuses all
    // seal under check = owner gets Pending, others refused at once
    public static SealVerdict Judge(Slot? slot, string? account, SealRule rule, out string? reason, out AvatarProtection? blocking)
        => Judge(slot, account, rule, below: true, out reason, out blocking);

    // only seals the slot is inside of. for inspecting part of a world, a sealed object further down blocks just that
    // object, not everything around it
    public static SealVerdict JudgeInside(Slot? slot, string? account, SealRule rule, out string? reason, out AvatarProtection? blocking)
        => Judge(slot, account, rule, below: false, out reason, out blocking);

    internal static SealVerdict JudgeEdit(Slot? slot, Lumora.Warden.IPermissionActor actor, User? inputUser, bool below, out string? reason)
        => JudgeEdit(slot, actor, inputUser, below, null, out reason);

    // placed = a slot going under parent, a market item only takes one from outside as an added part
    internal static SealVerdict JudgePlacing(Slot? placed, Slot? parent, Lumora.Warden.IPermissionActor actor, User? inputUser, out string? reason)
        => JudgeEdit(parent, actor, inputUser, below: false, placed, out reason);

    private static SealVerdict JudgeEdit(Slot? slot, Lumora.Warden.IPermissionActor actor, User? inputUser, bool below, Slot? placing,
        out string? reason)
    {
        reason = null;
        if (slot == null || slot.IsDestroyed)
            return SealVerdict.Allowed;
        string? account = inputUser != null ? AccountOf(inputUser) : actor is User user ? AccountOf(user) : actor.AccountKey;
        var home = actor.IsWorldContent ? ObjectBoundary.SlotOf(actor.ScriptHome as IWorldElement) : null;
        if (inputUser == null && actor.IsWorldContent && slot?.World?.LocalUser is { } local && actor.IsOwnGraphOf(local))
            account = AccountOf(local);
        if (!below && !NeedsEditJudgement(slot, account, home))
            return SealVerdict.Allowed;
        return Judge(slot, account, SealRule.Inspect, below, out reason, out _, home, editing: true, placing);
    }

    private static bool NeedsEditJudgement(Slot slot, string? account, Slot? scriptHome)
    {
        bool added = false;
        for (var at = slot; at != null; at = at.Parent)
        {
            if (!ReferenceEquals(at, slot) && IsUserRootSlot(at))
                break;
            if (at.GetComponent<AvatarProtection>() is { IsSigned: true, IsDestroyed: false } seal && !(added && seal.AddsParts))
            {
                if (seal.State == SealState.Broken)
                    return true;
                if ((seal.Covers & SealRule.Inspect) != 0 && !seal.IsOwnedBy(account)
                    && (scriptHome == null || !Covers(seal, scriptHome, below: false)))
                    return true;
            }
            if (IsUserRootSlot(at))
                break;
            added |= IsPartRoot(at, null);
        }
        return false;
    }

    // editing = the mutation gate, not looking inside
    private static SealVerdict Judge(Slot? slot, string? account, SealRule rule, bool below, out string? reason, out AvatarProtection? blocking,
        Slot? scriptHome = null, bool editing = false, Slot? placing = null)
    {
        reason = null;
        blocking = null;
        if (slot == null || slot.IsDestroyed || slot.World == null || CountIn(slot.World) == 0)
            return SealVerdict.Allowed;
        if (!below && !HasProtectionInParents(slot))
            return SealVerdict.Allowed;

        var seals = In(slot.World);
        List<AvatarProtection>? covering = null;
        foreach (var seal in seals)
        {
            if (Covers(seal, slot, below))
                (covering ??= new List<AvatarProtection>()).Add(seal);
        }
        if (covering == null)
            return SealVerdict.Allowed;
        // a protection another user stacked onto an object never locks the object's owner out
        var memo = Mixed(covering) ? new Dictionary<AvatarProtection, bool>() : null;
        var verdict = SealVerdict.Allowed;
        foreach (var seal in covering)
        {
            if (memo != null && IsIntruder(seal, seals, memo))
                continue;
            if (seal.State == SealState.Broken)
            {
                reason = ProtectionLocale.BrokenReason.Resolve();
                blocking = seal;
                return SealVerdict.Refused;
            }
            if ((seal.Covers & rule) == 0)
                continue;
            if (!seal.IsOwnedBy(account))
            {
                var let = seal.IsLicensed ? Lets(seal, slot, account, rule, below, editing, placing) : Let.No;
                if (let == Let.Wait)
                {
                    if (verdict == SealVerdict.Allowed)
                    {
                        verdict = SealVerdict.Pending;
                        reason = ProtectionLocale.CheckingReason.Resolve();
                        blocking = seal;
                    }
                    continue;
                }
                if (let == Let.No)
                {
                    if (rule == SealRule.Inspect && scriptHome != null && Covers(seal, scriptHome, below: false))
                        continue;
                    if (rule == SealRule.Inspect && OwnerSaidYes(slot.World, seal.Owner, account))
                        continue;
                    reason = ProtectionLocale.By(NameOf(slot.World, seal.Owner)).Resolve();
                    blocking = seal;
                    return SealVerdict.Refused;
                }
            }
            if (seal.State != SealState.Verified && verdict == SealVerdict.Allowed)
            {
                verdict = SealVerdict.Pending;
                reason = ProtectionLocale.CheckingReason.Resolve();
                blocking = seal;
            }
        }
        return verdict;
    }

    private static bool HasProtectionInParents(Slot slot)
    {
        if (!Registries.TryGetValue(slot.World, out var registry))
            return false;
        lock (registry)
        {
            for (var at = slot; at != null; at = at.Parent)
            {
                bool userRoot = IsUserRootSlot(at);
                if (userRoot && !ReferenceEquals(at, slot))
                    break;
                if (registry.Slots.ContainsKey(at))
                    return true;
                if (userRoot)
                    break;
            }
        }
        return false;
    }

    // the owner's per-session edit consent also lets that user inspect and change the owner's protected objects
    // wearing, saving and exporting stay owner only -xlinka
    private static bool OwnerSaidYes(World world, string? owner, string? account)
    {
        if (string.IsNullOrEmpty(owner) || string.IsNullOrEmpty(account))
            return false;
        foreach (var granter in world.GetAllUsers())
        {
            if (granter == null || granter.IsDestroyed || !string.Equals(AccountOf(granter), owner, StringComparison.Ordinal))
                continue;
            foreach (var asker in world.GetAllUsers())
            {
                if (asker != null && !asker.IsDestroyed && !ReferenceEquals(asker, granter)
                    && string.Equals(AccountOf(asker), account, StringComparison.Ordinal)
                    && SessionEditConsent.Allows(granter, asker))
                    return true;
            }
        }
        return false;
    }

    // PARTS STAY IN
    // consent lets another user change a protected object in place but its parts never leave it for them, no move, no
    // grab, no save of something else that points into it. only the owner takes it apart -xlinka

    // a seal over slot that refuses account, from above plus slot itself when rootToo, from below too when around
    // carried = the slot holds its own copy of the seal, so it isn't kept, it goes out protected
    private static AvatarProtection? SealOver(Slot slot, string? account, bool rootToo, bool around, bool carried = false)
    {
        if (slot == null || slot.IsDestroyed || slot.World == null || CountIn(slot.World) == 0)
            return null;
        var seals = In(slot.World);
        Dictionary<AvatarProtection, bool>? memo = null;
        foreach (var seal in seals)
        {
            if ((!rootToo && ReferenceEquals(seal.Slot, slot)) || !Covers(seal, slot, around) || (carried && CarriesCopyOf(seal, slot)))
                continue;
            if ((seal.State == SealState.Broken || !seal.IsOwnedBy(account)) && !IsIntruder(seal, seals, memo ??= new()))
                return seal;
        }
        return null;
    }

    // slot is part of another user's protected object, not the whole of it
    public static bool KeepsPart(Slot? slot, string? account)
        => slot?.World != null && HasProtectionInParents(slot) && SealOver(slot, account, rootToo: false, around: false, carried: true) != null;

    public static bool SameSeal(AvatarProtection a, AvatarProtection b)
        => string.Equals(a.Owner, b.Owner, StringComparison.Ordinal)
           && string.Equals(a.ItemId.Value, b.ItemId.Value, StringComparison.Ordinal)
           && string.Equals(a.Signature.Value, b.Signature.Value, StringComparison.Ordinal);

    // a copy a dispenser under this seal made for someone else's hand, with its own copy of the seal. a protected thing
    // in its own right then, not a part -xlinka
    private static bool CarriesCopyOf(AvatarProtection seal, Slot slot)
    {
        if (!Lumora.Warden.PermissionEngine.OwnContent || seal.State == SealState.Broken
            || slot.GetComponent<AvatarProtection>() is not { IsDestroyed: false, IsSigned: true } own || ReferenceEquals(own, seal)
            || !SameSeal(own, seal))
            return false;
        var mark = OwnParts.Component<GrabSpawnMark>(slot, m => ReferenceEquals(m.Instance.Target, slot));
        return mark?.Source.Target?.Slot is { IsDestroyed: false } dispenser && Covers(seal, dispenser, below: false);
    }

    // placed is a part of a protected thing account doesn't own, and newParent is outside it. engine work passes
    public static bool RefusesTakingOut(Slot placed, Slot newParent, string? account, out AvatarProtection? blocking)
    {
        blocking = null;
        if (placed.World == null || CountIn(placed.World) == 0 || Lumora.Warden.PermissionEngine.InSystemBypass)
            return false;
        var seals = In(placed.World);
        Dictionary<AvatarProtection, bool>? memo = null;
        foreach (var seal in seals)
        {
            if (ReferenceEquals(seal.Slot, placed) || !Covers(seal, placed, below: false) || Covers(seal, newParent, below: false))
                continue;
            if ((seal.State != SealState.Broken && seal.IsOwnedBy(account)) || IsIntruder(seal, seals, memo ??= new()))
                continue;
            if (HolderTakesSealed(seal, placed, account) || CarriesCopyOf(seal, placed))
                continue;
            blocking = seal;
            return true;
        }
        return false;
    }

    // a component copied or moved from a protected thing, its root too, onto a slot outside it
    public static bool RefusesComponentOut(Slot from, Slot to, string? account)
    {
        if (from.World == null || CountIn(from.World) == 0)
            return false;
        var seals = In(from.World);
        Dictionary<AvatarProtection, bool>? memo = null;
        foreach (var seal in seals)
        {
            if (!Covers(seal, from, below: false) || Covers(seal, to, below: false))
                continue;
            if ((seal.State != SealState.Broken && seal.IsOwnedBy(account)) || IsIntruder(seal, seals, memo ??= new()))
                continue;
            return true;
        }
        return false;
    }

    // only for a user's own move, a script retrying every frame would churn the card
    public static void TellKept(World world, AvatarProtection? blocking)
    {
        var actor = Lumora.Warden.PermissionEngine.CurrentActor;
        if (actor != null && !ReferenceEquals(actor, world.LocalUser))
            return;
        Tell(world, ProtectionLocale.By(NameOf(world, blocking?.Owner)), ProtectionLocale.PartsStay);
    }

    // what a save carries, asset parts from inside a protected object and whole slots inside, holding or around one
    // any of them owned by another user refuses the save
    public static bool RefusesCarrying(World world, List<Component>? assets, List<Slot>? slots, string? account, out string? reason)
    {
        reason = null;
        if (world == null || CountIn(world) == 0)
            return false;
        AvatarProtection? found = null;
        if (assets != null)
        {
            foreach (var asset in assets)
            {
                if (asset?.Slot is { } at && (found = SealOver(at, account, rootToo: true, around: false)) != null)
                    break;
            }
        }
        if (found == null && slots != null)
        {
            foreach (var slot in slots)
            {
                if (slot != null && (found = SealOver(slot, account, rootToo: true, around: true)) != null)
                    break;
            }
        }
        if (found == null)
            return false;
        reason = ProtectionLocale.CarriesParts(NameOf(world, found.Owner)).Resolve();
        return true;
    }

    public static SealVerdict Judge(Slot? slot, string? account, SealRule rule, out string? reason)
        => Judge(slot, account, rule, out reason, out _);

    public static SealVerdict Judge(Slot? slot, User? user, SealRule rule, out string? reason)
        => Judge(slot, AccountOf(user), rule, out reason, out _);

    // verified id, else for the local user the account signed in here, refusals here only bind this machine
    // a field not yet arrived must not refuse the owner. the authoritys decisions in SealKeeper never use this -xlinka
    public static string? AccountOf(User? user)
    {
        if (user == null)
            return null;
        var account = user.AccountId.Value;
        if (!string.IsNullOrEmpty(account))
            return account;
        return ReferenceEquals(user, user.World?.LocalUser) ? SealCloud.SignedInAccount : null;
    }

    public static string? ActingAccount(World? world)
    {
        var actor = Lumora.Warden.PermissionEngine.CurrentActor;
        if (actor is User user)
            return AccountOf(user);
        if (actor != null)
            return actor.AccountKey;
        return AccountOf(world?.LocalUser);
    }

    [ThreadStatic] private static int s_wearing;

    // wraps the copy made for wearing an avatar the owner can't change in place. the owner's own seal still pending
    // lets that copy through, same as the avatar itself
    public static WearingScope Wearing() => new(true);

    public readonly struct WearingScope : IDisposable
    {
        private readonly bool _open;

        public WearingScope(bool open)
        {
            _open = open;
            if (open)
                s_wearing++;
        }

        public void Dispose()
        {
            if (_open)
                s_wearing--;
        }
    }

    // for paths that cant wait, a pending seal refuses too except the copy made for wearing
    public static bool Refuses(Slot? slot, SealRule rule, out string? reason)
    {
        reason = null;
        if (slot?.World == null || CountIn(slot.World) == 0)
            return false;
        var verdict = Judge(slot, ActingAccount(slot.World), rule, out reason);
        return verdict == SealVerdict.Refused || (verdict == SealVerdict.Pending && s_wearing == 0);
    }

    public static bool RefusesHere(Slot? slot, SealRule rule, bool inside = false)
    {
        if (slot?.World == null || CountIn(slot.World) == 0)
            return false;
        var verdict = Judge(slot, ActingAccount(slot.World), rule, !inside, out _, out var blocking);
        // inspecting your own avatar stays allowed while its seal is pending, a check that cant finish with keys
        // unreachable would lock you out for good -xlinka
        if (verdict == SealVerdict.Allowed || (verdict == SealVerdict.Pending && rule == SealRule.Inspect))
            return false;
        TellRefused(slot.World, verdict, blocking);
        return true;
    }

    // NAMES

    public static string NameOf(World? world, string? ownerId)
    {
        if (string.IsNullOrEmpty(ownerId))
            return ProtectionLocale.SomeoneElse.Resolve();
        var directory = SealCloud.Directory;
        if (world != null && !world.IsDisposed)
        {
            foreach (var user in world.GetAllUsers())
            {
                if (user != null && !user.IsDestroyed && string.Equals(user.AccountId.Value, ownerId, StringComparison.Ordinal)
                    && !string.IsNullOrWhiteSpace(user.UserName.Value))
                {
                    directory?.NoteName(ownerId!, user.UserName.Value!);
                    return user.UserName.Value!;
                }
            }
        }
        return directory?.NameOf(ownerId!) ?? ProtectionLocale.SomeoneElse.Resolve();
    }

    // PROTECTING

    // only the users signed-in session account, only on items the user brought in
    // sealing another users object locks that user out of it
    public static bool MayProtect(Slot? slot, User? user, out LocaleText why) => MayProtect(slot, user, null, out why);

    // asking = the empty one attached for this request, which never counts against itself
    private static bool MayProtect(Slot? slot, User? user, AvatarProtection? asking, out LocaleText why)
    {
        why = default;
        var account = AccountOf(user);
        if (user == null || string.IsNullOrEmpty(account) || !string.Equals(SealCloud.SignedInAccount, account, StringComparison.Ordinal))
        {
            why = ProtectionLocale.FailedSignIn;
            return false;
        }
        var world = slot?.World;
        if (slot == null || slot.IsDestroyed || world == null || slot.IsRootSlot || slot.IsLocalElement || IsUserRootSlot(slot))
        {
            why = ProtectionLocale.FailedNotYours;
            return false;
        }
        if (IsCovered(slot) || OtherInChain(slot, asking))
        {
            why = ProtectionLocale.FailedAlready;
            return false;
        }
        byte owner = slot.ReferenceID.GetUserByte();
        bool mine = (RefIDConstants.IsValidUserByte(owner) && user!.HoldsByte(owner))
            || (world.IsAuthority && ReferenceEquals(world.LocalUser, user) && slot.ReferenceID.IsAuthorityID);
        if (!mine)
        {
            why = ProtectionLocale.FailedNotYours;
            return false;
        }
        return true;
    }

    public static void Protect(Slot? target)
    {
        var world = target?.World;
        if (target == null || world == null || HasOwn(target, AccountOf(world.LocalUser)))
            return;
        if (!MayProtect(target, world.LocalUser, out var why))
        {
            Tell(world, ProtectionLocale.FailedTitle, why);
            return;
        }
        target.AttachComponent<AvatarProtection>();
    }

    public static void ProtectImported(Slot? root)
    {
        var world = root?.World;
        if (root == null || root.IsDestroyed || world == null)
            return;
        if (!MayProtect(root, world.LocalUser, out var why))
        {
            LumoraLogger.Log($"Protection: '{root.Name.Value}' imported without Avatar Protection: {why.Resolve()}");
            return;
        }
        Request(root.AttachComponent<AvatarProtection>(runOnAttachBehavior: false), quiet: true);
    }

    // WEARING TAKES IT ALONG
    // wearing an avatar moves it out of its slot. a seal on that slot or above would stay behind and the avatar goes
    // on unprotected for anyone to jump into or save, so the seal over it gets copied onto it -xlinka

    // seals this machine asked for whose grant is still on the way, each with the copies carried off it meanwhile
    private static readonly ConditionalWeakTable<AvatarProtection, List<AvatarProtection>> Waiting = new();

    // the nearest signed seal strictly above slot, else the nearest with its grant on the way here. a user root ends the walk
    public static AvatarProtection? Over(Slot? slot)
    {
        AvatarProtection? waiting = null;
        for (var at = slot?.Parent; at != null && !at.IsRootSlot; at = at.Parent)
        {
            if (IsUserRootSlot(at))
                break;
            if (at.GetComponent<AvatarProtection>() is not { IsDestroyed: false } seal)
                continue;
            if (seal.IsSigned)
                return seal;
            if (waiting == null && IsWaiting(seal))
                waiting = seal;
        }
        return waiting;
    }

    private static bool IsWaiting(AvatarProtection seal)
    {
        lock (Waiting)
            return Waiting.TryGetValue(seal, out _);
    }

    // copies over onto onto, same fields, same signature, checks the same everywhere. caller already made sure over
    // is the wearers
    // a pending one passes its grant to the copy when the grant lands
    public static void CarryOnto(AvatarProtection? over, Slot? onto)
    {
        if (over == null || over.IsDestroyed || onto == null || onto.IsDestroyed || onto.GetComponent<AvatarProtection>() != null)
            return;
        if (over.IsSigned)
        {
            onto.AttachComponent<AvatarProtection>(runOnAttachBehavior: false).CopyFrom(over);
            return;
        }
        List<AvatarProtection>? copies;
        lock (Waiting)
            Waiting.TryGetValue(over, out copies);
        if (copies == null)
            return;
        var carried = onto.AttachComponent<AvatarProtection>(runOnAttachBehavior: false);
        lock (Waiting)
            copies.Add(carried);
    }

    private static List<AvatarProtection> TakeCopies(AvatarProtection seal)
    {
        lock (Waiting)
        {
            if (!Waiting.TryGetValue(seal, out var copies))
                return new List<AvatarProtection>();
            Waiting.Remove(seal);
            return copies;
        }
    }

    // after the seal it came off, a copy still under it is that seals already
    private static void FillCopies(World world, List<AvatarProtection> copies, SealGrant grant)
    {
        foreach (var copy in copies)
        {
            if (copy.IsDestroyed || copy.IsSigned || copy.Slot is not { IsDestroyed: false } at)
                continue;
            if (IsCovered(at))
            {
                DropCopy(world, copy);
                continue;
            }
            try
            {
                copy.Write(grant);
                LumoraLogger.Log($"Protection: '{at.Name.Value}' took its Avatar Protection along when it was put on");
            }
            catch (Exception ex)
            {
                LumoraLogger.Warn($"Protection: the Avatar Protection carried onto '{at.Name.Value}' could not be filled in: {ex.Message}");
                DropCopy(world, copy);
            }
        }
    }

    private static void DropCopies(World world, List<AvatarProtection> copies)
    {
        foreach (var copy in copies)
            DropCopy(world, copy);
    }

    private static void DropCopy(World world, AvatarProtection copy)
        => world.RunOnNextUpdate(() =>
        {
            if (!copy.IsDestroyed && !copy.IsSigned)
                copy.Destroy();
        });

    // any Avatar Protection on, above or below slot, signed or still waiting. a waiting one names no owner yet so a
    // second cant go on beside it
    private static bool OtherInChain(Slot slot, AvatarProtection? except)
    {
        for (var at = slot; at != null && !at.IsRootSlot; at = at.Parent)
        {
            if (!ReferenceEquals(at, slot) && IsUserRootSlot(at))
                break;
            if (at.GetComponent<AvatarProtection>() is { IsDestroyed: false } over && !ReferenceEquals(over, except))
                return true;
        }
        foreach (var under in OwnParts.Components<AvatarProtection>(slot))
        {
            if (!under.IsDestroyed && !ReferenceEquals(under, except))
                return true;
        }
        return false;
    }

    // this account's seal on the slot or above, signed or still waiting for its fields
    private static bool HasOwn(Slot slot, string? account)
    {
        if (string.IsNullOrEmpty(account))
            return false;
        for (var at = slot; at != null && !at.IsRootSlot; at = at.Parent)
        {
            if (IsUserRootSlot(at))
                return false;
            if (at.GetComponent<AvatarProtection>() is { IsDestroyed: false } seal && (!seal.IsSigned || seal.IsOwnedBy(account)))
                return true;
        }
        return false;
    }

    // empty seal attached here by hand or Protect. disallowed or unsigned by the service = removed with reason
    // a response landing after another user filled or removed it changes nothing
    internal static void RequestFor(AvatarProtection seal) => Request(seal, quiet: false);

    private static void Request(AvatarProtection seal, bool quiet)
    {
        var world = seal.World;
        var target = seal.Slot;
        if (world == null || target == null || seal.IsSigned)
            return;
        if (!MayProtect(target, world.LocalUser, seal, out var why))
        {
            if (quiet)
                LumoraLogger.Log($"Protection: '{target.Name.Value}' left without Avatar Protection: {why.Resolve()}");
            Reject(world, seal, why, quiet);
            return;
        }
        string account = AccountOf(world.LocalUser)!;
        string itemId = Guid.NewGuid().ToString("N");
        lock (Waiting)
            Waiting.AddOrUpdate(seal, new List<AvatarProtection>());
        _ = Task.Run(async () =>
        {
            ApiResponse<SealGrant> answer;
            try
            {
                answer = await SealCloud.RequestAsync(itemId).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                answer = ApiResponse<SealGrant>.FromException(ex);
            }
            world.RunSynchronously(() => Fill(world, seal, account, itemId, answer, quiet));
        });
    }

    // removed a frame later, a component can't remove itself mid-attach
    private static void Reject(World world, AvatarProtection seal, LocaleText why, bool quiet)
    {
        if (!quiet)
            Tell(world, ProtectionLocale.FailedTitle, why);
        world.RunOnNextUpdate(() =>
        {
            if (!seal.IsDestroyed && !seal.IsSigned)
                seal.Destroy();
        });
    }

    private static void Fill(World world, AvatarProtection seal, string account, string itemId, ApiResponse<SealGrant> answer, bool quiet)
    {
        var copies = TakeCopies(seal);
        if (world.IsDisposed)
            return;
        // the slot it was asked for can be gone by now, like an imports wrapper emptied when the avatar was put on
        // the copy carried onto the avatar still takes the grant -xlinka
        if (seal.IsDestroyed || seal.IsSigned)
        {
            if (answer is { Success: true, Data: { } late } && string.Equals(late.OwnerId, account, StringComparison.Ordinal)
                && string.Equals(late.ItemId, itemId, StringComparison.Ordinal))
                FillCopies(world, copies, late);
            else
                DropCopies(world, copies);
            return;
        }
        var target = seal.Slot;
        if (!answer.Success || answer.Data == null)
        {
            DropCopies(world, copies);
            LumoraLogger.Warn($"Protection: no Avatar Protection for '{target?.Name.Value}' ({(int)answer.Status}): {answer.Message}");
            var text = answer.Status switch
            {
                HttpStatusCode.Unauthorized => ProtectionLocale.FailedSignIn,
                HttpStatusCode.ServiceUnavailable or HttpStatusCode.NotFound or HttpStatusCode.RequestTimeout => ProtectionLocale.FailedUnavailable,
                _ when (int)answer.Status >= 500 => ProtectionLocale.FailedUnavailable,
                _ => ProtectionLocale.FailedService(answer.Message ?? ((int)answer.Status).ToString()),
            };
            Reject(world, seal, text, quiet);
            return;
        }
        var grant = answer.Data;
        if (!string.Equals(grant.OwnerId, account, StringComparison.Ordinal) || !string.Equals(grant.ItemId, itemId, StringComparison.Ordinal))
        {
            DropCopies(world, copies);
            LumoraLogger.Warn($"Protection: the Avatar Protection that came back is for {grant.OwnerId}/{grant.ItemId}, not {account}/{itemId}");
            Reject(world, seal, ProtectionLocale.FailedUnavailable, quiet);
            return;
        }
        if (target == null || IsCovered(target))
        {
            FillCopies(world, copies, grant);
            if (quiet)
                LumoraLogger.Log($"Protection: '{target?.Name.Value}' is under someone's Avatar Protection already; its own came off");
            Reject(world, seal, ProtectionLocale.FailedAlready, quiet);
            return;
        }
        try
        {
            seal.Write(grant);
        }
        catch (Exception ex)
        {
            DropCopies(world, copies);
            LumoraLogger.Warn($"Protection: the Avatar Protection on '{target.Name.Value}' could not be filled in: {ex.Message}");
            Reject(world, seal, ProtectionLocale.FailedService(ex.Message), quiet);
            return;
        }
        FillCopies(world, copies, grant);
        SealCloud.Directory?.Prefetch(account);
        LumoraLogger.Log($"Protection: '{target.Name.Value}' protected for {account} as {itemId}");
        if (!quiet)
            Tell(world, ProtectionLocale.DoneTitle, ProtectionLocale.DoneText);
    }

    // owner's own removal, from this machine
    public static bool RemoveProtection(AvatarProtection? seal)
    {
        var world = seal?.World;
        if (seal == null || seal.IsDestroyed || world == null)
            return false;
        if (!seal.IsVerifiedOwner(world.LocalUser))
        {
            Tell(world, ProtectionLocale.FailedTitle, ProtectionLocale.OnlyOwnerRemoves);
            return false;
        }
        seal.Destroy();
        Tell(world, ProtectionLocale.RemovedTitle, ProtectionLocale.RemovedText);
        return true;
    }

    // LEAVING

    internal static void NoteGone(AvatarProtection seal)
    {
        if (WasStruck(seal))
            return;
        var slot = seal.Slot;
        var world = seal.World;
        if (slot == null || world == null || world.IsDisposed || slot.IsDestroyed || !seal.IsSigned)
            return;
        bool byDecode = slot.RemovingComponentsByDecode;
        User? remover = byDecode ? slot.ComponentRemovalSender : world.LocalUser;
        string owner = seal.Owner;
        var root = ProtectedRootOf(slot);
        world.RunOnNextUpdate(() =>
        {
            if (slot.IsDestroyed || world.IsDisposed)
                return;
            // a second seal rejected by the single-instance rule leaves the first in place
            if (slot.GetComponent<AvatarProtection>() is { IsDestroyed: false, IsSigned: true })
                return;
            if (world.IsAuthority)
                SealKeeper.For(world)?.SealRemoved(root, owner, remover);
        });
    }

    internal static void NoteState(AvatarProtection seal)
    {
        var world = seal.World;
        if (world is { IsAuthority: true, IsDisposed: false })
            SealKeeper.For(world)?.Look(seal);
    }

    // LOADING AND SAVING

    // for anything not from a cloud record like a local file or clipboard, every sealed object not owned by this
    // account gets removed, bar a market item it holds
    // a published worlds sealed props still open since they come from its record, a sealed object copied out some
    // other way doesnt. returns how many were removed
    public static int DropForeign(Slot? root, string? account)
    {
        if (root == null || root.IsDestroyed || root.World == null || CountIn(root.World) == 0)
            return 0;
        var doomed = new List<Slot>();
        foreach (var seal in In(root.World))
        {
            var at = seal.Slot;
            if (seal.IsDestroyed || !seal.IsSigned || at == null || at.IsDestroyed || !IsWithin(at, root) || seal.IsOwnedBy(account)
                || HolderKeeps(seal, account))
                continue;
            var target = ProtectedRootOf(at);
            doomed.Add(IsWithin(target, root) ? target : at);
        }
        int count = 0;
        foreach (var slot in doomed)
        {
            if (slot.IsDestroyed || slot.IsRootSlot)
                continue;
            if (doomed.Exists(other => !ReferenceEquals(other, slot) && slot.IsDescendantOf(other)))
                continue;
            LumoraLogger.Log($"Protection: '{slot.Name.Value}' belongs to another account and only opens from its owner's saves; left out");
            slot.Destroy();
            count++;
        }
        return count;
    }

    // DropForeign for the local account. signed out = drop nothing, ownership is unknown and a users sealed items
    // must not vanish from a save just cos sign-in is still pending
    public static int DropForeignOnLoad(Slot? root)
    {
        var account = SealCloud.SignedInAccount;
        if (string.IsNullOrEmpty(account))
            account = root?.World?.LocalUser?.AccountId.Value;
        if (string.IsNullOrEmpty(account))
            return 0;
        int dropped = DropForeign(root, account);
        if (dropped > 0)
            Tell(root?.World, ProtectionLocale.LeftOutTitle, ProtectionLocale.LeftOutText(dropped));
        return dropped;
    }

    public static void LeaveOutOfWorldSave(World world, SaveControl control)
    {
        if (world == null || control == null || CountIn(world) == 0)
            return;
        string? account = AccountOf(world.LocalUser);
        var roots = new HashSet<Slot>();
        var intruders = Intruders(world);
        if (intruders.Count > 0)
            control.LeaveOutComponents(intruders);
        foreach (var seal in In(world))
        {
            var at = seal.Slot;
            if (seal.IsDestroyed || !seal.IsSigned || at == null || at.IsDestroyed || intruders.Contains(seal))
                continue;
            if (seal.State != SealState.Broken && (seal.IsOwnedBy(account) || HolderKeeps(seal, account)))
                continue;
            roots.Add(ProtectedRootOf(at));
        }
        if (roots.Count == 0)
            return;
        var assets = new HashSet<Component>();
        foreach (var root in roots)
        {
            foreach (var asset in root.CollectAssetDependencies())
                assets.Add(asset);
        }
        control.LeaveOut(roots, assets);
    }

    // TELLING

    public static void Tell(World? world, LocaleText title, LocaleText text)
        => ToolNotice.Say(world, title.Resolve(), text.Resolve());

    public static void TellRefused(World? world, SealVerdict verdict, AvatarProtection? blocking)
    {
        if (verdict == SealVerdict.Allowed)
            return;
        if (verdict == SealVerdict.Pending)
            Tell(world, ProtectionLocale.CheckingTitle, ProtectionLocale.CheckingText);
        else if (blocking?.State == SealState.Broken)
            Tell(world, ProtectionLocale.BrokenTitle, ProtectionLocale.BrokenText);
        else
            Tell(world, ProtectionLocale.By(NameOf(world, blocking?.Owner)), ProtectionLocale.RefusedText);
    }
}
