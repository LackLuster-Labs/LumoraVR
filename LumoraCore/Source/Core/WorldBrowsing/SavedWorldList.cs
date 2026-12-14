// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.WorldBrowsing;

// one of the account's named lists of worlds, kept by the server -xlinka
public sealed record SavedWorldList
{
    public const int NameLimit = 48;

    public string Id { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public int Count { get; init; }
    // newest first
    public IReadOnlyList<string> WorldIds { get; init; } = Array.Empty<string>();
    public DateTime UpdatedAt { get; init; }
}
