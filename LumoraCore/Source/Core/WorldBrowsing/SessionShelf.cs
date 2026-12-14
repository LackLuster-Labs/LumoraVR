// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Core.WorldBrowsing;

// sessions of one category, busiest first. empty Category holds sessions whose host picked none
public sealed class SessionShelf
{
    public string Category { get; }
    public int People { get; }
    public IReadOnlyList<LiveSession> Sessions { get; }

    internal SessionShelf(string category, int people, IReadOnlyList<LiveSession> sessions)
    {
        Category = category;
        People = people;
        Sessions = sessions;
    }
}
