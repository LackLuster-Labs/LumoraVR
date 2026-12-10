// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Nexus.Cloud;

namespace Lumora.Core.Components.Network;

public class SessionListEntry
{
    public string SessionId { get; set; } = null!;

    // groups sessions on one world card, empty when the host named none
    public string WorldId { get; set; } = "";

    // WorldId only when the session directory vouched for it, a LAN copy carries the host's own word. the one id a
    // guest may keep anything per world under - xlinka
    public string? ListedWorldId => Source == SessionSource.Internet && !string.IsNullOrEmpty(WorldId) ? WorldId : null;

    public bool Mature { get; set; }

    public bool HostIsWorldOwner { get; set; }

    public string Name { get; set; } = null!;

    public string Description { get; set; } = null!;

    public string HostUsername { get; set; } = null!;

    // stamped by the directory from the host's token. empty on LAN announcements
    public string HostUserId { get; set; } = "";

    public int ActiveUsers { get; set; }

    public int MaxUsers { get; set; }

    public SessionVisibility Visibility { get; set; }

    public Uri JoinUrl { get; set; } = null!;

    // joins pass all of these, the first is usually the hosts LAN card which only works inside its own network
    public List<Uri> JoinUrls { get; set; } = new();

    public IReadOnlyList<Uri> AllJoinUrls
        => JoinUrls.Count > 0 ? JoinUrls : JoinUrl != null ? new[] { JoinUrl } : Array.Empty<Uri>();

    public string ThumbnailUrl { get; set; } = null!;

    public string? ThumbnailBase64 { get; set; }

    public List<string> Tags { get; set; } = new();

    public List<string> UserList { get; set; } = new();

    // host build identity, empty from builds that don't publish one
    public string VersionHash { get; set; } = "";

    public SessionSource Source { get; set; } = SessionSource.Local;

    // relay region of the node holding it, empty when the host named none
    public string Region { get; set; } = "";

    // when the directory first listed it, null for LAN copies
    public DateTime? StartedUtc { get; set; }

    public bool HasSpace => ActiveUsers < MaxUsers;

    public override string ToString()
    {
        return $"{Name} ({ActiveUsers}/{MaxUsers}) - {HostUsername}";
    }
}
