// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI.Listing;

namespace Lumora.Core.Components.UI.Worlds;

internal sealed class SheetTiles : ListingItem
{
    public required IReadOnlyList<(string Id, string Name, string Line, string Icon)> Options;
    public required Func<string> Read;
    public required Action<string> Write;

    public SheetTiles(string key) : base(key)
    {
    }
}
