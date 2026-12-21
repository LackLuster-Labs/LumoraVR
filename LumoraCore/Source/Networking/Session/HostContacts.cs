// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Networking.Session;

// set only in server mode, the game's own host reads its social service - xlinka
public static class HostContacts
{
    public static IHostContacts? Server { get; set; }

    public const string NotLoaded = "The server hasn't got its owner's friends list yet. Try again in a moment";

    // a server's owner stands where a game host's own account does, never true off a server - xlinka
    public static bool IsServerOwner(string? accountId)
        => !string.IsNullOrEmpty(accountId) && Server?.SelfId is { Length: > 0 } owner && string.Equals(accountId, owner, System.StringComparison.Ordinal);
}
