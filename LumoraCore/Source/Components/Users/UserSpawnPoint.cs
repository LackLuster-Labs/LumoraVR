// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Math;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components;

[ComponentCategory("Users")]
public class UserSpawnPoint : Component, IWorldEventReceiver
{
    private readonly Dictionary<User, Slot> _userSlots = new();
    // local equipment build waits for the host-built scaffold to sync in and the User<->UserRoot link, retried from
    // OnUpdate -xlinka
    private readonly HashSet<User> _pendingOwnedEquip = new();
    private readonly List<User> _retryScratch = new();
    private readonly Dictionary<User, double> _respawnedAt = new();
    private const double RespawnSpacing = 1.0;

    public override void OnAwake()
    {
        base.OnAwake();
        World?.RegisterEventReceiver(this);
    }

    public override void OnDestroy()
    {
        World?.UnregisterEventReceiver(this);
        base.OnDestroy();
    }

    public new bool HasEventHandler(World.WorldEvent eventType)
    {
        return eventType == World.WorldEvent.OnUserJoined ||
               eventType == World.WorldEvent.OnUserLeft;
    }

    public override void OnUserJoined(User user)
    {
        if (user == null) return;
        // a server's own user stays bodyless, only the people joining it get one - xlinka
        if (Engine.IsDedicatedServer && user.IsHost)
            return;

        // authority builds the avatar scaffold for EVERY user and replicates it, clients only receive it -xlinka
        if (World.IsAuthority)
            BuildSharedScaffoldFor(user);

        // each peer builds ITS OWN equipment, hand tool rig + context menu, under its replicated avatar root in its
        // own RefID byte so the owner owns the writes, no bypass needed. never build a remote users equipment, it
        // replicates in from its owner -xlinka
        if (ReferenceEquals(user, World.LocalUser))
            TryBuildOwnedEquipment(user);
    }

    private void BuildSharedScaffoldFor(User user)
    {
        if (_userSlots.TryGetValue(user, out var existing))
        {
            if (existing != null && !existing.IsRemoved)
                return;
            _userSlots.Remove(user);
        }

        LumoraLogger.Debug($"UserSpawnPoint: [Authority] Building scaffold for '{user.UserName.Value ?? "(null)"}', RefID={user.ReferenceID}");
        try
        {
            using var setup = EnterUserSetup();
            var userName = user.UserName.Value;
            if (string.IsNullOrEmpty(userName))
                userName = $"User_{user.ReferenceID}";

            var userSlot = World.RootSlot.AddSlot($"User {userName}");
            userSlot.Persistent.Value = false;

            // a SpawnZone here or anywhere in the world picks a point away from other users. without one
            // users stack on this slot
            var area = Slot.GetComponent<SpawnZone>() ?? World.RootSlot.GetComponentInChildren<SpawnZone>();
            if (area != null && area.CanSpawnUser())
            {
                userSlot.LocalPosition.Value = World.RootSlot.GlobalPointToLocal(area.PickSpawnPoint());
                userSlot.LocalRotation.Value = area.TurnUser.Value
                    ? World.RootSlot.GlobalRotationToLocal(area.SpawnRotation)
                    : Slot.LocalRotation.Value;
            }
            else
            {
                userSlot.LocalPosition.Value = Slot.LocalPosition.Value;
                userSlot.LocalRotation.Value = Slot.LocalRotation.Value;
            }
            _userSlots[user] = userSlot;

            var userRoot = userSlot.AttachComponent<UserRoot>();
            userRoot.Initialize(user);
            GetBuilder().BuildSharedScaffold(userRoot);
        }
        catch (Exception ex)
        {
            LumoraLogger.Error($"UserSpawnPoint: Failed to build scaffold for '{user.UserName.Value}': {ex.Message}\n{ex.StackTrace}");
        }
    }

    // old body goes first, releasing held items it doesnt own. two close calls like press and body watch build one body -xlinka
    public void Respawn(User user)
    {
        if (user == null || user.IsDestroyed || World == null || !World.IsAuthority)
            return;
        double now = World.TotalTime;
        if (_respawnedAt.TryGetValue(user, out var last) && now - last < RespawnSpacing
            && LocalBodyWatch.IsWhole(user, user.Root))
            return;
        _respawnedAt[user] = now;

        LumoraLogger.Log($"UserSpawnPoint: Respawning '{user.UserName.Value}'");
        using (EnterUserSetup())
        {
            if (_userSlots.TryGetValue(user, out var tracked) && tracked != null && !tracked.IsDestroyed)
                TakeDown(tracked, user);
            var current = user.Root?.Slot;
            if (current != null && !current.IsDestroyed && !ReferenceEquals(current, tracked))
                TakeDown(current, user);
        }
        _userSlots.Remove(user);
        BuildSharedScaffoldFor(user);
    }

    private static void TakeDown(Slot body, User user)
    {
        LetGoOfOthersThings(body, user);
        body.Destroy();
    }

    // new body for the local user, hand tools and context menu go on once its scaffold syncs in
    public void RebuildOwnedEquipment(User user)
    {
        if (user != null && ReferenceEquals(user, World?.LocalUser))
            _pendingOwnedEquip.Add(user);
    }

    // needs the host-built scaffold synced in and the User<->UserRoot link set. re-queues for an OnUpdate retry if
    // scaffold/controllers/root aren't ready or a join-window denial throws -xlinka
    private void TryBuildOwnedEquipment(User user)
    {
        var root = user.Root;
        var leftController = root?.Slot?.FindChild("Tracking Space", recursive: false)?.FindChild("LeftController", recursive: false);
        if (root == null || root.Slot == null || leftController == null)
        {
            _pendingOwnedEquip.Add(user);
            return;
        }

        try
        {
            // pin the local users byte so rig slots read as owned by the permission gate, locally and on the host
            // host = authority byte while the world is being built, a no-op scope, item byte in a frozen one -xlinka
            using (World.EnterLocalUserAllocation())
            {
                GetBuilder().BuildOwnedEquipment(root);
            }
            _pendingOwnedEquip.Remove(user);
            FavouriteAvatar.Arrived(World);
        }
        catch (Exception)
        {
            // ownership lag, the write authorizes once the User<->UserRoot link resolves. retry quietly from OnUpdate -xlinka
            _pendingOwnedEquip.Add(user);
        }
    }

    public override void OnUpdate(float delta)
    {
        if (_pendingOwnedEquip.Count == 0)
            return;

        _retryScratch.Clear();
        _retryScratch.AddRange(_pendingOwnedEquip);
        foreach (var u in _retryScratch)
        {
            if (u == null || u.IsDestroyed)
            {
                _pendingOwnedEquip.Remove(u!);
                continue;
            }
            if (ReferenceEquals(u, World.LocalUser))
                TryBuildOwnedEquipment(u);
            else
                _pendingOwnedEquip.Remove(u);
        }
    }

    public override void OnUserLeft(User user)
    {
        if (user == null) return;
        _pendingOwnedEquip.Remove(user);
        _respawnedAt.Remove(user);
        if (!World.IsAuthority) return;
        if (_userSlots.TryGetValue(user, out var slot))
        {
            using (EnterUserSetup())
            {
                LetGoOfOthersThings(slot, user);
                slot.Destroy();
            }
            _userSlots.Remove(user);
        }
    }

    // runs before the leaver's body goes. anything in the hands that belongs to the world or to other users drops
    // into the world, the leaver's own things go with the body - xlinka
    private static void LetGoOfOthersThings(Slot body, User leaver)
    {
        byte leaverByte = leaver.AllocationID.Value;
        if (!RefIDConstants.IsValidUserByte(leaverByte))
            leaverByte = leaver.ReferenceID.GetUserByte();
        bool Leavers(byte b) => b == leaverByte || leaver.IsItemByte(b);
        foreach (var grabbable in OwnParts.Components<Grabbable>(body))
        {
            var hand = grabbable.GrabberRef.Value;
            var item = grabbable.Slot;
            if (item == null || item.IsDestroyed || Leavers(item.ReferenceID.GetUserByte()) || !item.IsDescendantOf(body))
                continue;
            // Disconnect can beat the deferred check for an item dropped this update.
            if (hand.IsNull)
                grabbable.RecoverOrphanedGrab();
            else if (Leavers(hand.GetUserByte()))
                grabbable.ReleaseForLeaver(body);
        }
        // something held by physics was never under the body, only the GripPull on it is
        var pulls = new List<Interaction.GripPull>();
        OwnParts.Components(body, pulls);
        foreach (var pull in pulls)
        {
            if (pull.Item.Target is not { IsDestroyed: false, HeldWithPhysics.Value: true, Slot: { IsDestroyed: false } thing } item
                || !ReferenceEquals(item.GrabberRef.Target, pull.Hand))
                continue;
            if (Leavers(thing.ReferenceID.GetUserByte()))
                thing.Destroy();
            else
                item.ReleaseForLeaver(body);
        }
    }

    // runs past the gate, a Social or Event freeze would block the host building any body, its own included
    // authority only and only the worlds own spawn point, one a visitor brought in gets no pass -xlinka
    private IDisposable? EnterUserSetup()
        => World is { IsAuthority: true } world && ReferenceID.IsAuthorityID ? world.DataModelPermissions?.EnterSystemBypass() : null;

    public override void OnFocusChanged(World.WorldFocus focus) { }
    public override void OnWorldDestroy() { }

    private IAvatarAssembler GetBuilder()
    {
        return Slot.GetComponent<AvatarAssembler>() ?? Slot.AttachComponent<AvatarAssembler>();
    }
}
