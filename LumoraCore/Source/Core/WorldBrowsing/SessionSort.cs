// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.WorldBrowsing;

public enum SessionSort
{
    Busiest,
    Newest,
    // most friends first, then busiest
    Friends,
    // lowest round trip to the session's region first
    Nearest,
    Name,
}
