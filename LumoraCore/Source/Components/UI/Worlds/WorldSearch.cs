// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.WorldBrowsing;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Components.UI.Worlds;

internal enum SearchSort
{
    People,
    Popular,
    New,
    Updated,
    Random,
}

internal enum SearchShow
{
    Friends,
    Space,
    Standalone,
    Lan,
    Hosting,
    Groups,
    Featured,
}

// one result of a search, a published world, live or not, or a world known only from its sessions
internal sealed class SearchResult
{
    public string Key = string.Empty;
    public PublishedWorldInfo? World;
    public readonly List<LiveSession> Sessions = new();

    public int People
    {
        get
        {
            int total = 0;
            foreach (var session in Sessions)
                total += session.People;
            return total;
        }
    }
}

// live sessions and a page of published worlds made into one list. a published world's sessions sit on its own card,
// the rest group by world. busiest-first puts people first, every other order keeps the content service's order
// and adds the worlds only known live after it - xlinka
internal static class WorldSearch
{
    // the session categories mapped to the world categories the content service tags worlds with
    public static string? WorldTagFor(string category) => category switch
    {
        "hangout" => "hangout",
        "games" => "game",
        "music" => "music",
        "art" => "art",
        "building" => "tools",
        "learning" => "education",
        "exploring" => "exploration",
        "roleplay" => "roleplay",
        "avatars" => "avatars",
        "events" => "events",
        _ => null,
    };

    public static WorldSort ServiceSort(SearchSort sort) => sort switch
    {
        SearchSort.People => WorldSort.Busiest,
        SearchSort.New => WorldSort.New,
        SearchSort.Updated => WorldSort.Updated,
        SearchSort.Random => WorldSort.Random,
        _ => WorldSort.Popular,
    };

    // a filter only live sessions can answer, a world with nobody in it can't be on this network or hosted by you
    public static bool LiveOnly(ICollection<SearchShow> show, WorldMode? mode)
        => mode != null || show.Contains(SearchShow.Lan) || show.Contains(SearchShow.Hosting) || show.Contains(SearchShow.Groups)
           || show.Contains(SearchShow.Friends) || show.Contains(SearchShow.Space);

    // a filter only a world record can answer
    public static bool RecordOnly(ICollection<SearchShow> show, ICollection<string> hiddenLabels)
        => show.Contains(SearchShow.Featured) || show.Contains(SearchShow.Standalone) || hiddenLabels.Count > 0;

    // the session filters the directory query can't take
    public static bool Passes(LiveSession session, ICollection<SearchShow> show, WorldMode? mode, ICollection<string> myGroups)
    {
        if (show.Contains(SearchShow.Lan) && session.Source != Lumora.Core.Components.Network.SessionSource.Local)
            return false;
        if (show.Contains(SearchShow.Hosting) && !session.IsMine)
            return false;
        if (show.Contains(SearchShow.Groups) && (session.GroupId.Length == 0 || !myGroups.Contains(session.GroupId)))
            return false;
        if (mode != null && !string.Equals(session.Mode, mode.Value.ToString(), StringComparison.OrdinalIgnoreCase))
            return false;
        return true;
    }

    public static List<SearchResult> Merge(IReadOnlyList<LiveSession> sessions, IReadOnlyList<PublishedWorldInfo> published,
        SearchSort sort, bool liveOnly, bool recordOnly, bool firstPage)
    {
        var byKey = new Dictionary<string, SearchResult>(StringComparer.Ordinal);
        var live = new List<SearchResult>();
        foreach (var session in sessions)
        {
            string key = session.Published ? "pub|" + session.WorldId : "group|" + WorldGroup.KeyOf(session.Entry);
            if (!byKey.TryGetValue(key, out var result))
            {
                result = new SearchResult { Key = key };
                byKey[key] = result;
                live.Add(result);
            }
            result.Sessions.Add(session);
        }

        var worlds = new List<SearchResult>(published.Count);
        foreach (var world in published)
        {
            string key = "pub|" + world.Id;
            if (byKey.TryGetValue(key, out var result))
            {
                result.World = world;
                live.Remove(result);
            }
            else
            {
                result = new SearchResult { Key = key, World = world };
                byKey[key] = result;
            }
            worlds.Add(result);
        }

        var merged = new List<SearchResult>(worlds.Count + live.Count);
        if (sort == SearchSort.People)
        {
            if (firstPage)
                merged.AddRange(live);
            merged.AddRange(worlds);
            // stable, equal head counts keep the service's order
            var order = new Dictionary<SearchResult, int>();
            for (int i = 0; i < merged.Count; i++)
                order[merged[i]] = i;
            merged.Sort((a, b) =>
            {
                int byPeople = b.People.CompareTo(a.People);
                return byPeople != 0 ? byPeople : order[a].CompareTo(order[b]);
            });
        }
        else
        {
            merged.AddRange(worlds);
            if (firstPage)
            {
                live.Sort((a, b) => b.People.CompareTo(a.People));
                merged.AddRange(live);
            }
        }

        if (liveOnly)
            merged.RemoveAll(r => r.Sessions.Count == 0);
        if (recordOnly)
            merged.RemoveAll(r => r.World == null);
        return merged;
    }
}
