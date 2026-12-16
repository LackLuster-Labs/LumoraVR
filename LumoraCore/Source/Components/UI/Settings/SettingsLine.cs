// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Helio.UI.Listing;

namespace Lumora.Core.Components.UI;

// a line of the list that holds a few things side by side: cards of pages, switches that need half a line, short fields
internal sealed class SettingsLine : ListingItem
{
    public readonly List<ListingItem> Items = new();
    // how many the line has room for, one with fewer keeps the rest empty so they all line up
    public int Places = 1;

    public SettingsLine(string key, string kind) : base(key) => Kind = kind;

    public bool Holds(string key) => Items.Exists(item => item.Key == key);
}
