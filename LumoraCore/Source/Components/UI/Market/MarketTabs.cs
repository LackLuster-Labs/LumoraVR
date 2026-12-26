// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI.Listing;

namespace Lumora.Core.Components.UI.Market;

// the parts of a sheet side by side, one picked
internal sealed class MarketTabs : ListingItem
{
    public required IReadOnlyList<(string Icon, string Word, string Count)> Options;
    public required Func<int> Read;
    public required Action<int> Write;

    public MarketTabs(string key) : base(key)
    {
    }
}
