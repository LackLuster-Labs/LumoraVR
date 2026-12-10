// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.WorldBrowsing;

public enum WorldSort
{
    // visits with a seven day half-life, so old favourites sink unless people still go
    Popular,
    New,
    Updated,
    Random,
    // most people in its live sessions right now
    Busiest,
}
