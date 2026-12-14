// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.WorldBrowsing;

// a place the account was, kept by the server, newest first -xlinka
public sealed record RecentVisit
{
    public string Key { get; init; } = string.Empty;
    // a published world's id, null for anything else
    public string? WorldId { get; init; }
    public string? SessionId { get; init; }
    public string Name { get; init; } = string.Empty;
    public string? HostName { get; init; }
    public string? HostUserId { get; init; }
    public string? ThumbnailHash { get; init; }
    public DateTime VisitedAt { get; init; }
    // set while the world is published and the account may still see it
    public PublishedWorldInfo? World { get; init; }
}
