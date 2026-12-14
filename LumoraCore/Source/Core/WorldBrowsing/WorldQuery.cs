// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.WorldBrowsing;

// a published world search, every part optional -xlinka
public sealed record WorldQuery
{
    // name, description, creator name or a tag
    public string? Text { get; init; }
    public WorldSort Sort { get; init; } = WorldSort.Popular;
    // world category tags, every one must match
    public IReadOnlyList<string>? Categories { get; init; }
    // content labels the person doesn't want in this search
    public IReadOnlyList<string>? HideLabels { get; init; }
    public bool StandaloneOnly { get; init; }
    // only worlds with a live session holding a friend, or with room, right now
    public bool WithFriends { get; init; }
    public bool WithSpace { get; init; }
    // an account or group id
    public string? Creator { get; init; }
    public bool? Featured { get; init; }
    // the seed a random page answered with, keeps the next page in the same order
    public string? Seed { get; init; }
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 24;
}
