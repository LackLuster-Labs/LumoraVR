// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Helio.UI.Listing;

// Path = category stack, empty = root. Search pushed down so a query-backed source filters at the far end
// Offset/Count = page window, a list-backed source ignores it and returns everything -xlinka
public readonly struct ListingQuery
{
    public static readonly IReadOnlyList<string> RootPath = Array.Empty<string>();

    public readonly IReadOnlyList<string> Path;
    public readonly string Search;
    public readonly int Offset;
    // 0 = everything from Offset on
    public readonly int Count;

    public ListingQuery(IReadOnlyList<string>? path, string? search, int offset = 0, int count = 0)
    {
        Path = path ?? RootPath;
        Search = search ?? string.Empty;
        Offset = offset < 0 ? 0 : offset;
        Count = count < 0 ? 0 : count;
    }

    public ListingQuery Window(int offset, int count) => new ListingQuery(Path, Search, offset, count);

    public bool SamePathAndSearch(in ListingQuery other)
        => Search == other.Search && PathsEqual(Path, other.Path);

    public static bool PathsEqual(IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        if (ReferenceEquals(a, b))
            return true;
        if (a.Count != b.Count)
            return false;
        for (int i = 0; i < a.Count; i++)
        {
            if (!string.Equals(a[i], b[i], StringComparison.Ordinal))
                return false;
        }
        return true;
    }
}

public enum ListingFetch
{
    // requested window is in the buffer, short = end of data
    Ready,
    // source still resolving, raises Changed when the page lands and the view retries. cloud source defers without an await -xlinka
    Pending,
}

public interface IListingSource
{
    event Action<IListingSource, ListingChangeEvent>? Changed;

    // -1 when unknown until paged through
    int TotalCount(in ListingQuery query);

    // appends the window to page, never clears it, the view owns that buffer
    ListingFetch Fetch(in ListingQuery query, List<ListingItem> page);
}

public static class ListingSearch
{
    public static bool Matches(ListingItem item, string search)
    {
        if (string.IsNullOrWhiteSpace(search))
            return true;
        return Contains(item.Label, search)
            || Contains(item.Detail, search)
            || Contains(item.Key, search);
    }

    private static bool Contains(string? haystack, string needle)
        => !string.IsNullOrEmpty(haystack) && haystack.Contains(needle, StringComparison.OrdinalIgnoreCase);
}
