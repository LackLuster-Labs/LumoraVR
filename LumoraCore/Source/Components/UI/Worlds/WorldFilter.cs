// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.WorldBrowsing;

namespace Lumora.Core.Components.UI.Worlds;

internal sealed class WorldFilter
{
    // null = the order the list on show has by itself
    public SearchSort? Picked;
    public SearchSort Sort => Picked ?? SearchSort.People;
    public readonly HashSet<SearchShow> Show = new();
    public WorldMode? Mode;
    public string Category = string.Empty;
    public readonly HashSet<string> LeftOut = new(StringComparer.Ordinal);

    public readonly HashSet<string> Groups = new(StringComparer.Ordinal);

    public int Count => (Picked == null ? 0 : 1) + Show.Count + (Mode == null ? 0 : 1) + (Category.Length == 0 ? 0 : 1) + LeftOut.Count;

    public bool Any => Count > 0;

    public void Clear()
    {
        Picked = null;
        Show.Clear();
        Mode = null;
        Category = string.Empty;
        LeftOut.Clear();
    }

    public void Toggle(SearchShow show)
    {
        if (!Show.Remove(show))
            Show.Add(show);
    }

    public void Leave(string label)
    {
        if (!LeftOut.Remove(label))
            LeftOut.Add(label);
    }

    // true when only live sessions can match, world records cant answer these filters
    public bool OnlyOpen => WorldSearch.LiveOnly(Show, Mode) && !Show.Contains(SearchShow.Friends) && !Show.Contains(SearchShow.Space);

    public WorldQuery Query(string text, int page, int size, string? seed)
    {
        var tag = WorldSearch.WorldTagFor(Category);
        return new WorldQuery
        {
            Text = text.Length > 0 ? text : null,
            Sort = WorldSearch.ServiceSort(Sort),
            Categories = tag != null ? new[] { tag } : null,
            HideLabels = LeftOut.Count > 0 ? new List<string>(LeftOut) : null,
            StandaloneOnly = Show.Contains(SearchShow.Standalone),
            WithFriends = Show.Contains(SearchShow.Friends),
            WithSpace = Show.Contains(SearchShow.Space),
            Featured = Show.Contains(SearchShow.Featured) ? true : null,
            Seed = Sort == SearchSort.Random ? seed : null,
            Page = page,
            PageSize = size,
        };
    }

    public SessionFilter Sessions(string text) => new()
    {
        Text = text.Length > 0 ? text : null,
        Category = Category.Length > 0 ? Category : null,
        HasSpace = Show.Contains(SearchShow.Space),
        WithFriends = Show.Contains(SearchShow.Friends),
        // the Hosted by me filter needs the sessions you are in and the ones you host
        IncludeOpenHere = true,
        Sort = SessionSort.Busiest,
    };
}
