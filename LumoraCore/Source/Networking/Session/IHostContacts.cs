// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Networking.Session;

// who the host counts as itself, a friend or blocked, for the Friends door. a server has no social service of its own
// and answers with its owner's lists - xlinka
public interface IHostContacts
{
    bool IsReady { get; }
    string? SelfId { get; }
    bool IsFriend(string userId);
    bool IsBlocked(string userId);
    // the door turned away an account the lists don't know, they may be behind - xlinka
    void RefusedUnknown(string userId);
}
