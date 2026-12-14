// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.WorldBrowsing;

// every part optional, an empty filter lists every joinable session busiest first -xlinka
public sealed record SessionFilter
{
    // name, description, host or world name, any part
    public string? Text { get; init; }
    public string? Category { get; init; }
    public string? Language { get; init; }
    public string? Mood { get; init; }
    public string? Region { get; init; }
    public string? WorldId { get; init; }
    public bool HasSpace { get; init; }
    public bool WithFriends { get; init; }
    // sessions this machine is in already
    public bool IncludeOpenHere { get; init; }
    public SessionSort Sort { get; init; } = SessionSort.Busiest;
}
