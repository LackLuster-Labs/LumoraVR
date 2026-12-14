// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Lumora.Nexus.Cloud;

// GET /api/sessions wire contract. - xlinka
public sealed class SessionListingDto
{
    public string SessionId { get; set; } = "";

    // set by the directory, the published worlds id when its content service vouched for the host, else a hash of the
    // host and the id it named, else empty
    public string WorldIdentifier { get; set; } = "";

    public bool Mature { get; set; }

    // host is on the published world owner's side
    public bool HostIsWorldOwner { get; set; }

    // set by the backend from the host's token, never host-supplied
    public string HostUserId { get; set; } = "";

    // also from the host's token, can't be spoofed
    public string HostUsername { get; set; } = "";

    public string Name { get; set; } = "";
    public string Description { get; set; } = "";

    // host-advertised connection URLs, best first
    public List<string> SessionUrls { get; set; } = new();

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public SessionVisibility AccessLevel { get; set; } = SessionVisibility.Public;

    public int MaxUsers { get; set; }
    public int ActiveUsers { get; set; }
    public List<string> UserList { get; set; } = new();
    public List<string> Tags { get; set; } = new();
    public bool IsHeadless { get; set; }
    public string AppVersion { get; set; } = "";

    // empty when the host didn't publish one
    public string CompatibilityHash { get; set; } = "";

    public string? ThumbnailUrl { get; set; }
    public DateTime CreatedUtc { get; set; }
    public DateTime LastHeartbeatUtc { get; set; }
    public long UptimeSeconds { get; set; }

    // relay region the host is held in, "default" or empty when it named none
    public string Region { get; set; } = "";
}
