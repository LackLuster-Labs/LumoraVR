// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Helio.UI.Listing;

namespace Lumora.Core.Components.UI;

// key stays stable while listed. the row writes the target into a ref for its own parts to read
public readonly struct ListEntry
{
    public readonly string Key;
    public readonly string Name;
    public readonly IWorldElement? Entity;

    public ListEntry(string key, string name, IWorldElement? entity)
    {
        Key = key ?? string.Empty;
        Name = name ?? string.Empty;
        Entity = entity;
    }
}

// entries return in listed order. changes raised unfiltered, the list searches through Matches
// Reset = nothing listed so far is valid, the list reads everything again
public interface IListEntrySource : IWorldElement
{
    event Action<ListEntry, ListingChange>? EntriesChanged;

    void CollectEntries(string search, List<ListEntry> into);

    bool Matches(in ListEntry entry, string search);
}
