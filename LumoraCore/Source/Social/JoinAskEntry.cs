// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Social;

public sealed class JoinAskEntry
{
    public required string Key { get; init; }
    public required string AccountId { get; init; }
    public required World World { get; init; }
    public string Name { get; internal set; } = string.Empty;
    public string NameColor { get; internal set; } = string.Empty;
    public string? AvatarHash { get; internal set; }
    public bool AnimatedPictures { get; internal set; }
    // the guest here who passed them on, null when they asked this account itself
    public string? FriendName { get; internal set; }
    // this account cant invite here, so its yes only puts them to the host and co-hosts
    public bool PassesOn { get; internal set; }
    // said yes, the invite or the hosts answer is on its way
    public bool Working { get; internal set; }

    internal IncomingJoinAsk? Ask { get; init; }
}
