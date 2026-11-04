// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Networking.Sync;
using Lumora.Warden;

namespace Lumora.Fluids;

// wire writes only from the user whose root holds the member, read when judged. permission gate is never used
// host-side writes skip this rule, the engine's consent gate holds those -xlinka
public static class WearerRule
{
    public static User? WearerOf(SyncElement member) => (member.Parent as Component)?.Slot?.ActiveUser;

    public static MessageValidity CheckSender(SyncElement member, User? sender)
    {
        var wearer = WearerOf(member);
        if (sender != null && wearer != null && ReferenceEquals(sender, wearer))
            return MessageValidity.Valid;
        return MessageValidity.Conflict;
    }

    // wearer record tried to reshape its own array, refused, an honest client never sends that
    public static MessageValidity Reshaped(SyncElement member, User? sender, string what)
    {
        return MessageValidity.Conflict;
    }
}
