// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Lumora.Core.Components;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Components.Interaction;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Security;

// authority only, removes protected objects with a broken or badly stripped seal and sealed avatars worn by
// someone else
// when an owners last session leaves their protected content goes too, world authored content stays - xlinka
public sealed class SealKeeper
{
    private const double Interval = 0.5;
    private const double PruneEvery = 60.0;
    // seconds an empty account id gets to fill in before the user counts as a guest
    // a joiner's account is written with the user, a mid-session sign in lands once its proof is checked
    private const double AccountGrace = 15.0;

    public const string KindBroken = "broken";
    public const string KindWorn = "worn";
    public const string KindStripped = "stripped";

    private static readonly ConditionalWeakTable<World, SealKeeper> Keepers = new();

    private readonly World _world;
    private double _nextTick;
    private double _nextPrune;
    private readonly Dictionary<User, (string Account, double Since)> _accounts = new();
    // bytes of an account's visits that left while another visit of it stayed
    private readonly Dictionary<string, Dictionary<byte, string?>> _earlier = new(StringComparer.Ordinal);

    private SealKeeper(World world)
    {
        _world = world;
        world.AddFramePass(Tick);
        world.UserRemoved += OnUserRemoved;
    }

    // null anywhere but the authority
    public static SealKeeper? For(World? world)
    {
        // users own space shows nothing to other users, no session to keep
        if (world == null || world.IsDisposed || !world.IsAuthority || ComponentExecutionPolicy.IsUserspace(world))
            return null;
        return Keepers.GetValue(world, static w => new SealKeeper(w));
    }

    public void Look(AvatarProtection seal) => _nextTick = 0;

    private void Tick()
    {
        if (_world.IsDisposed || !_world.IsAuthority)
            return;
        double now = _world.TotalTime;
        if (now < _nextTick)
            return;
        _nextTick = now + Interval;
        try
        {
            ScanSeals();
            if (now >= _nextPrune)
            {
                _nextPrune = now + PruneEvery;
                var left = new List<User>();
                foreach (var user in _accounts.Keys)
                {
                    if (user.IsDestroyed)
                        left.Add(user);
                }
                foreach (var user in left)
                    _accounts.Remove(user);
            }
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"Protection: the authority's pass failed: {ex.Message}");
        }
    }

    private bool Settled(User user)
    {
        var account = user.AccountId.Value ?? string.Empty;
        double now = _world.TotalTime;
        if (!_accounts.TryGetValue(user, out var seen) || seen.Account != account)
        {
            seen = (account, now);
            _accounts[user] = seen;
        }
        if (account.Length > 0)
            return true;
        if (now - seen.Since < AccountGrace)
            return false;
        if (ReferenceEquals(user, _world.LocalUser) && SealCloud.SignedInAccount != null)
            return false;
        return _world.Session?.Connections?.IsAccountSettling(user) != true;
    }

    // SEALS

    private void ScanSeals()
    {
        if (ItemSeals.CountIn(_world) == 0)
            return;
        // intruders first, so nothing below removes the object because of a protection another user stacked onto it
        foreach (var intruder in ItemSeals.Intruders(_world))
            Strike(intruder);
        foreach (var seal in ItemSeals.In(_world))
        {
            var slot = seal.Slot;
            if (seal.IsDestroyed || slot == null || slot.IsDestroyed)
                continue;
            if (seal.State == SealState.Broken)
            {
                Remove(ItemSeals.ProtectedRootOf(slot), KindBroken, seal.Owner);
                continue;
            }
            if (seal.State != SealState.Verified)
                continue;
            var wearer = slot.ActiveUserRoot?.ActiveUser;
            if (wearer == null)
            {
                if (seal.IsLicensed && slot.ActiveUserRoot == null)
                    TakeOutStanding(seal, slot);
                continue;
            }
            if (seal.IsOwnedBy(wearer.AccountId.Value) || !Settled(wearer))
                continue;
            // a holder of the listing wears it like its owner. an unanswered check takes nobody's avatar off
            if (seal.IsLicensed && MarketLicences.HoldOf(seal.Listing, wearer.AccountId.Value) != MarketHold.None)
                continue;
            // A rejected grip can leave a standing avatar below the user's hand, inside the rig.
            if ((seal.Covers & SealRule.Equip) != 0 && DetachFromHand(slot))
                continue;
            if (OwnParts.Above<AvatarEquipManager>(slot) != null)
                Remove(ItemSeals.ProtectedRootOf(slot), KindWorn, seal.Owner);
        }
    }

    // a market item stands in the world only for whoever brought it with an own licence. a trial never gets spawned
    // out and a shared copy of somebody else's stays theirs
    private void TakeOutStanding(AvatarProtection seal, Slot slot)
    {
        byte b = slot.ReferenceID.GetUserByte();
        if (!RefIDConstants.IsValidUserByte(b) || _world.UserHoldingByte(b) is not { IsDestroyed: false } bringer)
            return;
        var account = bringer.AccountId.Value;
        if (seal.IsOwnedBy(account) || !Settled(bringer))
            return;
        if (MarketLicences.HoldOf(seal.Listing, account) is MarketHold.Own or MarketHold.Unknown)
            return;
        Remove(ItemSeals.ProtectedRootOf(slot), KindWorn, seal.Owner);
    }

    private static bool DetachFromHand(Slot slot)
    {
        for (var at = slot; at != null && !OwnParts.IsBody(at); at = at.Parent)
        {
            if (Grabber.IsHolderSlot(at.Parent))
                return at.GetComponent<Grabbable>()?.TryDetachHeldAvatar() == true;
        }
        return false;
    }

    // only the stacked-on component goes, the thing and its own protection stay. not a strip, nothing gets taken out for it
    private void Strike(AvatarProtection intruder)
    {
        var slot = intruder.Slot;
        if (intruder.IsDestroyed || slot == null || slot.IsDestroyed)
            return;
        LumoraLogger.Log($"Protection: took {intruder.Owner}'s Avatar Protection off '{slot.Name.Value}', which already had someone else's");
        ItemSeals.Strike(intruder);
        try
        {
            using (_world.DataModelPermissions?.EnterSystemBypass())
                intruder.Destroy();
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"Protection: could not take the stacked Avatar Protection off '{slot.Name.Value}': {ex.Message}");
        }
    }

    // called from the seal's own removal, a frame after it left a slot that still exists
    internal void SealRemoved(Slot root, string owner, User? remover)
    {
        if (root == null || root.IsDestroyed)
            return;
        if (remover != null && !string.IsNullOrEmpty(owner) && string.Equals(remover.AccountId.Value, owner, StringComparison.Ordinal))
            return;
        LumoraLogger.Log($"Protection: {remover?.UserName.Value ?? "someone"} took the Avatar Protection off '{root.Name.Value}', which is {owner}'s");
        Remove(root, KindStripped, owner);
    }

    // after the owners last session leaves, protected content only goes when both the seal and the object came
    // from bytes granted to that accounts visits
    // pending signatures count, the bytes current holder gets checked and world authored content stays - xlinka
    private void OnUserRemoved(User user)
    {
        if (_world.IsDisposed || !_world.IsAuthority || user == null)
            return;
        var account = user.AccountId.Value;
        if (string.IsNullOrEmpty(account))
            return;
        var brought = BytesOf(user, account);
        foreach (var other in _world.GetAllUsers())
        {
            if (other != null && !ReferenceEquals(other, user) && !other.IsDestroyed
                && string.Equals(other.AccountId.Value, account, StringComparison.Ordinal))
            {
                // the last of them takes these along when it goes
                if (!_earlier.TryGetValue(account, out var kept))
                    _earlier[account] = kept = new Dictionary<byte, string?>();
                foreach (var (b, holder) in brought)
                    kept[b] = holder;
                return;
            }
        }
        if (_earlier.Remove(account, out var before))
        {
            foreach (var (b, holder) in before)
                brought.TryAdd(b, holder);
        }
        if (ItemSeals.CountIn(_world) == 0)
            return;
        var going = new List<Slot>();
        foreach (var seal in ItemSeals.In(_world))
        {
            var slot = seal.Slot;
            if (seal.IsDestroyed || slot == null || slot.IsDestroyed || (seal.IsSigned && !seal.IsOwnedBy(account)))
                continue;
            if (!Brought(seal, brought) || !Brought(slot, brought))
                continue;
            var root = LeavingRootOf(slot, brought);
            if (!going.Contains(root))
                going.Add(root);
        }
        foreach (var root in going)
            RemoveLeft(root, account, brought);
    }

    // the bytes this visit minted in, each with the holder the host gave it, so a byte handed on later doesn't count
    private Dictionary<byte, string?> BytesOf(User user, string account)
    {
        var allocator = _world.RefIDAllocator;
        var bytes = new Dictionary<byte, string?>();
        foreach (var b in new[] { user.AllocationID.Value, user.ReferenceID.GetUserByte(), user.ItemAllocationID.Value })
        {
            if (RefIDConstants.IsValidUserByte(b))
                bytes[b] = allocator?.HolderOf(b);
        }
        // an earlier visit whose byte went back to the pool, not handed on, still names the account as its holder
        var key = RefIDAllocator.HolderKey(account, null);
        for (int b = RefIDConstants.FIRST_USER_BYTE; b <= RefIDConstants.MAX_USER_BYTE && allocator != null; b++)
        {
            if (allocator.HolderOf((byte)b) == key)
                bytes[(byte)b] = key;
        }
        return bytes;
    }

    private bool Brought(IWorldElement element, Dictionary<byte, string?> bytes)
    {
        byte b = element.ReferenceID.GetUserByte();
        return RefIDConstants.IsValidUserByte(b) && bytes.TryGetValue(b, out var holder)
            && _world.RefIDAllocator?.HolderOf(b) == holder;
    }

    // as far up as ProtectedRootOf, never past what the owner brought, so the owners hat on another users avatar goes
    // and the avatar stays
    private Slot LeavingRootOf(Slot sealSlot, Dictionary<byte, string?> brought)
    {
        var top = ItemSeals.ProtectedRootOf(sealSlot);
        var at = sealSlot;
        while (!ReferenceEquals(at, top) && at.Parent is { } up && Brought(up, brought))
            at = up;
        return at;
    }

    private void RemoveLeft(Slot target, string account, Dictionary<byte, string?> brought)
    {
        if (target == null || target.IsDestroyed || target.IsRootSlot || target.GetComponent<UserRoot>() != null)
            return;
        var manager = OwnParts.Above<AvatarEquipManager>(target);
        bool worn = manager != null && ReferenceEquals(manager.CurrentAvatar.Target, target);
        string name = target.Name.Value ?? string.Empty;
        LumoraLogger.Log($"Protection: taking '{name}' out of '{_world.Name}', {account} who protected it left");
        try
        {
            using (_world.DataModelPermissions?.EnterSystemBypass())
            {
                if (worn)
                    manager!.RemoveAvatar(target);
                LowerOthersOut(target, brought);
                if (!target.IsDestroyed)
                    target.Destroy();
            }
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"Protection: could not take '{name}' out: {ex.Message}");
        }
    }

    // stuff other users put inside isn't the owner's, reparent it onto the world in place. a user sitting in it gets
    // reparented by the destroy itself
    private void LowerOthersOut(Slot root, Dictionary<byte, string?> brought)
    {
        var lower = new List<Slot>();
        var pending = new Stack<Slot>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            foreach (var child in pending.Pop().Children)
            {
                if (child.IsLocalElement || OwnParts.IsBody(child))
                    continue;
                if (Brought(child, brought))
                    pending.Push(child);
                else
                    lower.Add(child);
            }
        }
        foreach (var slot in lower)
        {
            if (!slot.IsDestroyed)
                slot.SetParent(_world.RootSlot, preserveGlobalTransform: true);
        }
    }

    // TAKING THINGS OUT

    private void Remove(Slot? target, string? kind, string owner)
    {
        if (target == null || target.IsDestroyed || target.IsRootSlot || target.GetComponent<UserRoot>() != null)
            return;
        if (target.ActiveUserRoot != null && ItemSeals.ObjectRootOf(target) == null)
            return;
        var bringer = ItemSeals.BringerOf(target);
        var manager = OwnParts.Above<AvatarEquipManager>(target);
        bool worn = manager != null && ReferenceEquals(manager.CurrentAvatar.Target, target);
        string name = target.Name.Value ?? string.Empty;
        LumoraLogger.Log($"Protection: taking '{name}' out of '{_world.Name}' ({kind ?? "owner left"}, {owner})");
        try
        {
            using (_world.DataModelPermissions?.EnterSystemBypass())
            {
                if (worn)
                    manager!.RemoveAvatar(target);
                if (!target.IsDestroyed)
                    target.Destroy();
            }
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"Protection: could not take '{name}' out: {ex.Message}");
            return;
        }
        if (kind == null || bringer == null || bringer.IsDestroyed)
            return;
        // notice lives under the bringers root where the edit consent gate refuses this pass's user
        // authority action so it bypasses the gate like the removal -xlinka
        using (_world.DataModelPermissions?.EnterSystemBypass())
            bringer.Root?.GetRegisteredComponent<AvatarEquipManager>()?.PostProtectionNotice(kind, worn, owner, name);
    }
}
