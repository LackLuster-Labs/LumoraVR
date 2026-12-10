// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.WorldBrowsing;

// what a host tells the session lists about a session. null leaves that part as it is -xlinka
public sealed record SessionListing
{
    public const int DescriptionLimit = 512;

    public string? Name { get; init; }
    public string? Description { get; init; }
    public string? Language { get; init; }
    public string? Category { get; init; }
    public IReadOnlyList<string>? Moods { get; init; }
}
