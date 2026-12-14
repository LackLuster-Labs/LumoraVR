// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.WorldBrowsing;

// one page of published worlds. Error is a service code, null when it worked -xlinka
public sealed record WorldPage
{
    public IReadOnlyList<PublishedWorldInfo> Items { get; init; } = Array.Empty<PublishedWorldInfo>();
    public long Total { get; init; }
    public int Page { get; init; } = 1;
    public int PageSize { get; init; }
    public string? Seed { get; init; }
    // a saved list's worlds that went away or can't be opened any more
    public IReadOnlyList<string> Unavailable { get; init; } = Array.Empty<string>();
    public string? Error { get; init; }
    public bool Ok => Error == null;

    internal static WorldPage Failed(string code, int page = 1, int pageSize = 0) => new() { Error = code, Page = page, PageSize = pageSize };
}
