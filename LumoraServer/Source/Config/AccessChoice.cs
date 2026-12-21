// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Server.Config;

// Group is the group's members only whatever the group's own default, GroupOpen opens the group's session to anyone,
// both tagged with the group - xlinka
public enum AccessChoice
{
    Public,
    Registered,
    Friends,
    FriendsOfFriends,
    Group,
    Private,
    LAN,
    GroupOpen,
}
