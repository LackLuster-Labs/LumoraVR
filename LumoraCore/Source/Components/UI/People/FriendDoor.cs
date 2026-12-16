// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.UI;

// what the join button beside a friend can do right now
internal enum FriendDoor
{
    None,
    Join,
    // restricted, but this account can ask to join
    Ask,
    Asked,
    Waiting,
    Failed,
    Invited,
    // a greyed Join with the reason
    Shut,
}
