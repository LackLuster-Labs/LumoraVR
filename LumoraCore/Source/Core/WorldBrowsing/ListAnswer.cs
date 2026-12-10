// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.WorldBrowsing;

// codes are too-many-lists, list-full, bad-name, not-found, signed-out, unreachable -xlinka
public sealed record ListAnswer(SavedWorldList? List, string? Error)
{
    public bool Ok => Error == null;
}
