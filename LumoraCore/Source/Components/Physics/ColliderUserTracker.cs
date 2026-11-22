// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

[ComponentCategory("Physics")]
public class ColliderUserTracker : Component
{
    public readonly SyncRefList<User> UsersInside;

    private readonly List<User> _users = new();

    public bool IsLocalUserInside { get; private set; }
    public bool IsAnyUserInside => UsersInside.Count > 0;
    public int NumberOfUsersInside => UsersInside.Count;

    public ColliderUserTracker()
    {
        UsersInside = new SyncRefList<User>(this);
    }

    public override void OnAwake()
    {
        base.OnAwake();
        World?.RegisterEventReceiver(this);
    }

    // checked by the world's pass every fifth update, no frame counting in its own update
    public override void OnStart()
    {
        base.OnStart();
        if (World != null)
            ColliderUserRound.For(World).Add(this);
    }

    public override void OnDestroy()
    {
        World?.UnregisterEventReceiver(this);
        if (World != null)
            ColliderUserRound.For(World).Remove(this);
        base.OnDestroy();
    }

    public new bool HasEventHandler(World.WorldEvent eventType)
        => eventType == World.WorldEvent.OnUserLeft;

    public override void OnUserLeft(User user)
    {
        // leaving peer cant remove its own entry. RawTarget since the leavers reference already reads empty
        if (World.IsAuthority && user != null && UsersInside.FindIndex(entry => ReferenceEquals(entry.RawTarget, user)) is >= 0 and var index)
            UsersInside.RemoveAt(index);
    }

    // runs every fifth update, skipped when disabled or inactive
    internal void Look()
    {
        if (IsDestroyed || !Enabled.Value || Slot is not { IsActive: true })
            return;

        var localUser = World?.LocalUser;
        if (localUser != null)
            IsLocalUserInside = TestUserInside(localUser);

        // the list replicates and guests may not write it, so the host keeps it for everyone
        if (World is not { IsAuthority: true })
            return;

        World.GetAllUsers(_users);
        foreach (var user in _users)
        {
            if (TestUserInside(user))
            {
                if (!UsersInside.Contains(user))
                    UsersInside.Add(user);
            }
            else
            {
                UsersInside.Remove(user);
            }
        }
        _users.Clear();
    }

    // point-in-bounds against each enabled collider on this slot, in its local space. approximates capsule vs shape
    // test point is the user root lifted a little so standing on a floor-level volume still counts
    private bool TestUserInside(User user)
    {
        var rootSlot = user.Root?.Slot;
        if (rootSlot == null)
            return false;

        float3 point = rootSlot.GlobalPosition + new float3(0f, 0.1f, 0f);

        var components = Slot.Components;
        for (int i = 0; i < components.Count; i++)
        {
            if (components[i] is not Collider collider || !collider.Enabled)
                continue;
            float3 local = collider.Slot.GlobalPointToLocal(point);
            var bounds = collider.GetLocalBounds();
            if (local.x >= bounds.Min.x && local.x <= bounds.Max.x &&
                local.y >= bounds.Min.y && local.y <= bounds.Max.y &&
                local.z >= bounds.Min.z && local.z <= bounds.Max.z)
                return true;
        }
        return false;
    }
}
