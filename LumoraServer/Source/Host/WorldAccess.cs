// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Server.Config;

namespace Lumora.Server.Host;

public static class WorldAccess
{
    public static World.WorldAccessLevel Level(AccessChoice access) => access switch
    {
        AccessChoice.Public => World.WorldAccessLevel.Anyone,
        AccessChoice.Registered => World.WorldAccessLevel.RegisteredUsers,
        AccessChoice.Friends => World.WorldAccessLevel.Contacts,
        AccessChoice.FriendsOfFriends => World.WorldAccessLevel.ContactsPlus,
        AccessChoice.Group => World.WorldAccessLevel.GroupMembers,
        AccessChoice.GroupOpen => World.WorldAccessLevel.GroupPublic,
        AccessChoice.LAN => World.WorldAccessLevel.LAN,
        _ => World.WorldAccessLevel.Private,
    };

    public static bool IsGroup(AccessChoice access) => access is AccessChoice.Group or AccessChoice.GroupOpen;

    // only GroupOpen opens a group's session, a config can't inherit an open default by accident - xlinka
    public static GroupHosting Hosting(AccessChoice access, string groupId, string? tag)
        => new(groupId, tag ?? string.Empty, MembersOnly: access != AccessChoice.GroupOpen);

    // exactly this access whatever the open or the save gave it, Group and GroupOpen move the session onto the group
    // the way the game does and anything else takes it off one first. world thread - xlinka
    public static void Take(World world, AccessChoice access, string? groupId, string? tag)
    {
        var settings = world.Configuration;
        if (settings == null || world.IsDestroyed)
            return;
        if (IsGroup(access))
        {
            if (!string.IsNullOrEmpty(groupId))
                GroupHostingSwitch.Apply(world, Hosting(access, groupId, tag), World.WorldAccessLevel.Private);
            return;
        }
        if (!string.IsNullOrEmpty(settings.HostGroupId.Value))
            GroupHostingSwitch.Apply(world, null, World.WorldAccessLevel.Private);
        // straight onto the field, the open's join level clamp has no Registered and turns it Private
        using (world.EnterConfigEdit())
            settings.AccessLevel.Value = Level(access);
    }

    public static string Word(World.WorldAccessLevel level) => level switch
    {
        World.WorldAccessLevel.Anyone => "Public",
        World.WorldAccessLevel.RegisteredUsers => "Registered",
        World.WorldAccessLevel.Contacts => "Friends",
        World.WorldAccessLevel.ContactsPlus => "FriendsOfFriends",
        World.WorldAccessLevel.GroupMembers or World.WorldAccessLevel.GroupPlus => "Group",
        World.WorldAccessLevel.GroupPublic => "GroupOpen",
        World.WorldAccessLevel.LAN => "LAN",
        _ => "Private",
    };
}
