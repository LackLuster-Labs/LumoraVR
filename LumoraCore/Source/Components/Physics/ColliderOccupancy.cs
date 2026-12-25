// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

[ComponentCategory("Physics")]
public class ColliderOccupancy : Component
{
    // the part of each person that has to be inside. Root is the play space, walking round the room leaves it behind
    public readonly Sync<UserRoot.UserNode> Point;

    public readonly SyncRefList<User> UsersInside;

    // outputs a copy or a drive can read, each machine works them out itself and writes them locally like a driven
    // value, so they never broadcast and never save - xlinka
    [NonPersistent]
    [OldName("IsLocalUserInside")]
    public readonly Sync<bool> LocalUserInside;
    [NonPersistent]
    [OldName("IsAnyUserInside")]
    public readonly Sync<bool> AnyoneInside;
    [NonPersistent]
    [OldName("NumberOfUsersInside")]
    public readonly Sync<int> UserCount;

    private readonly List<User> _users = new();

    public ColliderOccupancy()
    {
        Point = new Sync<UserRoot.UserNode>(this, UserRoot.UserNode.Feet);
        UsersInside = new SyncRefList<User>(this);
        LocalUserInside = new Sync<bool>(this, false);
        AnyoneInside = new Sync<bool>(this, false);
        UserCount = new Sync<int>(this, 0);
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

    internal void Look()
    {
        if (IsDestroyed || !Enabled.Value || Slot is not { IsActive: true })
            return;

        var localUser = World?.LocalUser;
        if (localUser != null)
            LocalUserInside.SetValueSilently(TestUserInside(localUser));

        // the list replicates and guests may not write it, so the host keeps it for everyone
        if (World is { IsAuthority: true })
        {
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
        AnyoneInside.SetValueSilently(UsersInside.Count > 0);
        UserCount.SetValueSilently(UsersInside.Count);
    }

    // point in bounds per enabled collider in its local space, a rough stand-in for capsule vs shape
    // a floor point gets lifted a little so standing on a floor level volume still counts
    private bool TestUserInside(User user)
    {
        var root = user.Root;
        if (root == null || root.IsDestroyed || root.Slot == null)
            return false;

        var node = Point.Value is > UserRoot.UserNode.None and <= UserRoot.UserNode.View ? Point.Value : UserRoot.UserNode.Feet;
        float3 point = root.GetGlobalPosition(node);
        if (node is UserRoot.UserNode.Feet or UserRoot.UserNode.GroundProjectedHead or UserRoot.UserNode.Root)
            point += new float3(0f, 0.1f, 0f);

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
