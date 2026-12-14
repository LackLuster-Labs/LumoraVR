// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.WorldBrowsing;

// every live session of one world on this machine's list, friends' sessions first then busiest -xlinka
public sealed class LiveWorld
{
    public string WorldId { get; }
    public IReadOnlyList<LiveSession> Sessions { get; }
    public int People { get; }
    public int Capacity { get; }
    public IReadOnlyList<FriendInfo> Friends { get; }

    // a friend's session with room, else the busiest with room, else null. never one this machine is in
    public LiveSession? Pick { get; }

    public bool Any => Sessions.Count > 0;

    internal LiveWorld(string worldId, IReadOnlyList<LiveSession> sessions, int people, int capacity, IReadOnlyList<FriendInfo> friends, LiveSession? pick)
    {
        WorldId = worldId;
        Sessions = sessions;
        People = people;
        Capacity = capacity;
        Friends = friends;
        Pick = pick;
    }

    internal static LiveWorld Empty(string worldId)
        => new(worldId ?? string.Empty, Array.Empty<LiveSession>(), 0, 0, Array.Empty<FriendInfo>(), null);
}
