// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using Lumora.Nexus.Cloud;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.WorldBrowsing;

// published worlds from the content service. a record read here is shared with the world lookup the orbs and doors
// use, refusals are kept as codes so a gone world isn't asked for again every frame -xlinka
public static partial class WorldDirectory
{
    private const int MaxPageSize = 100;
    private const int BusiestReach = 100;
    private static readonly TimeSpan RecordAge = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan AskGap = TimeSpan.FromSeconds(30);
    private static readonly ConcurrentDictionary<string, (PublishedWorldInfo? World, string? Error, DateTime At)> Records = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, DateTime> AskedAt = new(StringComparer.Ordinal);

    public static Task<WorldPage> PopularAsync(int page = 1, int pageSize = 24) => SearchAsync(new WorldQuery { Sort = WorldSort.Popular, Page = page, PageSize = pageSize });

    public static Task<WorldPage> NewestAsync(int page = 1, int pageSize = 24) => SearchAsync(new WorldQuery { Sort = WorldSort.New, Page = page, PageSize = pageSize });

    public static Task<WorldPage> UpdatedAsync(int page = 1, int pageSize = 24) => SearchAsync(new WorldQuery { Sort = WorldSort.Updated, Page = page, PageSize = pageSize });

    public static Task<WorldPage> FeaturedAsync(int page = 1, int pageSize = 24)
        => SearchAsync(new WorldQuery { Sort = WorldSort.Updated, Featured = true, Page = page, PageSize = pageSize });

    public static Task<WorldPage> RandomAsync(string? seed = null, int page = 1, int pageSize = 24)
        => SearchAsync(new WorldQuery { Sort = WorldSort.Random, Seed = seed, Page = page, PageSize = pageSize });

    public static Task<WorldPage> BusiestAsync(int pageSize = 24) => SearchAsync(new WorldQuery { Sort = WorldSort.Busiest, PageSize = pageSize });

    // a member of a group sees every world the group lets them open, anyone else its listed ones
    public static Task<WorldPage> ByCreatorAsync(string ownerId, int page = 1, int pageSize = 24)
        => SearchAsync(new WorldQuery { Sort = WorldSort.New, Creator = ownerId, Page = page, PageSize = pageSize });

    // a group's own world list for its members, each world as far as the member's role opens it. someone outside the
    // group gets its listed worlds instead -xlinka
    public static async Task<WorldPage> GroupWorldsAsync(string groupId, int page = 1, int pageSize = 24)
    {
        page = System.Math.Max(1, page);
        pageSize = System.Math.Clamp(pageSize, 1, MaxPageSize);
        var client = Client;
        if (client == null || string.IsNullOrWhiteSpace(groupId))
            return WorldPage.Failed("unreachable", page, pageSize);
        if (!SignedIn)
            return await ByCreatorAsync(groupId, page, pageSize).ConfigureAwait(false);
        try
        {
            var read = await client.GetGroupPublishedWorlds(groupId, page, pageSize).ConfigureAwait(false);
            if (read.Status == HttpStatusCode.Forbidden)
                return await ByCreatorAsync(groupId, page, pageSize).ConfigureAwait(false);
            if (read.Failed || read.Data == null)
                return WorldPage.Failed(CodeOf(read), page, pageSize);
            RememberAll(read.Data.Items);
            return new WorldPage { Items = read.Data.Items, Total = read.Data.Total, Page = read.Data.Page, PageSize = read.Data.PageSize };
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"WorldDirectory: reading a group's worlds failed - {ex.Message}");
            return WorldPage.Failed("unreachable", page, pageSize);
        }
    }

    public static async Task<WorldPage> SearchAsync(WorldQuery query)
    {
        query ??= new WorldQuery();
        int page = System.Math.Max(1, query.Page);
        int size = System.Math.Clamp(query.PageSize, 1, MaxPageSize);
        if (query.Sort == WorldSort.Busiest)
            return await BusiestPageAsync(query, page, size).ConfigureAwait(false);
        var client = Client;
        if (client == null)
            return WorldPage.Failed("unreachable", page, size);

        var required = new List<string>();
        foreach (var category in query.Categories ?? Array.Empty<string>())
        {
            if (WorldTags.Normalize(category) is { } tag && !required.Contains(tag))
                required.Add(tag);
        }
        if (query.StandaloneOnly)
            required.Add(WorldPlatforms.Tag(WorldPlatforms.Standalone));
        var excluded = WorldLabels.Clean(query.HideLabels).Select(WorldLabels.Tag).ToList();
        PublishedWorldSearch Ask(bool withLabels) => new()
        {
            Text = string.IsNullOrWhiteSpace(query.Text) ? null : query.Text.Trim(),
            Required = withLabels ? required : required.Where(t => !t.StartsWith(WorldPlatforms.TagPrefix, StringComparison.Ordinal)).ToList(),
            Excluded = withLabels ? excluded : null,
            Owner = string.IsNullOrWhiteSpace(query.Creator) ? null : query.Creator.Trim(),
            Featured = query.Featured,
            Mature = AccountEmail.AgeFlag ? "include" : null,
            Sort = query.Sort switch
            {
                WorldSort.New => WorldSorts.New,
                WorldSort.Updated => WorldSorts.Updated,
                WorldSort.Random => WorldSorts.Random,
                _ => WorldSorts.Popular,
            },
            Seed = query.Sort == WorldSort.Random ? query.Seed : null,
            Page = page,
            PageSize = size,
        };
        try
        {
            var read = await client.SearchPublishedWorlds(Ask(true)).ConfigureAwait(false);
            // a service from before labels refuses their tags. none of its worlds has one, so leaving labels out
            // changes nothing, and none says it works on standalone, so that filter finds nothing there -xlinka
            if (read.Failed && read.Error == "bad-tag" && (excluded.Count > 0 || query.StandaloneOnly))
            {
                if (query.StandaloneOnly)
                    return new WorldPage { Page = page, PageSize = size };
                read = await client.SearchPublishedWorlds(Ask(false)).ConfigureAwait(false);
            }
            if (read.Failed || read.Data == null)
                return WorldPage.Failed(CodeOf(read), page, size);
            RememberAll(read.Data.Items);
            IReadOnlyList<PublishedWorldInfo> items = read.Data.Items;
            if (query.WithFriends || query.WithSpace)
                items = items.Where(w => LiveFits(w.Id, query)).ToList();
            return new WorldPage { Items = items, Total = read.Data.Total, Page = read.Data.Page, PageSize = read.Data.PageSize, Seed = read.Data.Seed };
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"WorldDirectory: world search failed - {ex.Message}");
            return WorldPage.Failed("unreachable", page, size);
        }
    }

    public static async Task<WorldAnswer> GetWorldAsync(string worldId, bool fresh = false)
    {
        if (string.IsNullOrWhiteSpace(worldId))
            return new WorldAnswer(null, "not-found");
        if (!fresh && Records.TryGetValue(worldId, out var known) && DateTime.UtcNow - known.At < RecordAge)
            return new WorldAnswer(known.World, known.Error);
        var client = Client;
        if (client == null)
            return new WorldAnswer(null, "unreachable");
        AskedAt[worldId] = DateTime.UtcNow;
        try
        {
            var read = await client.GetPublishedWorld(worldId).ConfigureAwait(false);
            if (read.Success && read.Data != null)
            {
                Remember(read.Data);
                Bump();
                return new WorldAnswer(read.Data, null);
            }
            string code = CodeOf(read);
            if (read.Status is HttpStatusCode.Gone or HttpStatusCode.NotFound or HttpStatusCode.Forbidden)
            {
                Records[worldId] = (null, code, DateTime.UtcNow);
                if (read.Status != HttpStatusCode.Forbidden)
                    PublishedWorldLookup.RememberGone(worldId, code);
                Bump();
            }
            return new WorldAnswer(null, code);
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"WorldDirectory: world read failed - {ex.Message}");
            return new WorldAnswer(null, "unreachable");
        }
    }

    // last known record, asks for a fresh one when it's old. Revision moves when it lands
    public static PublishedWorldInfo? Cached(string worldId)
    {
        if (string.IsNullOrEmpty(worldId) || !worldId.StartsWith("W-", StringComparison.Ordinal))
            return null;
        var now = DateTime.UtcNow;
        bool known = Records.TryGetValue(worldId, out var record);
        if ((!known || now - record.At >= RecordAge) && (!AskedAt.TryGetValue(worldId, out var asked) || now - asked >= AskGap))
        {
            AskedAt[worldId] = now;
            _ = GetWorldAsync(worldId, fresh: true);
        }
        return known ? record.World : null;
    }

    public static async Task<WorldAnswer> SetLikedAsync(string worldId, bool liked)
    {
        var client = Client;
        if (client == null || !SignedIn)
            return new WorldAnswer(Peek(worldId), "signed-out");
        try
        {
            var read = await client.SetWorldLiked(worldId, liked).ConfigureAwait(false);
            if (read.Failed || read.Data == null)
                return new WorldAnswer(Peek(worldId), CodeOf(read));
            var world = Peek(worldId);
            if (world != null)
            {
                world = world with { Likes = read.Data.Likes, Liked = read.Data.Liked };
                Remember(world);
            }
            Bump();
            return new WorldAnswer(world, null);
        }
        catch (Exception ex)
        {
            Logging.Logger.Warn($"WorldDirectory: like failed - {ex.Message}");
            return new WorldAnswer(Peek(worldId), "unreachable");
        }
    }

    // the record if one is known, never asks
    internal static PublishedWorldInfo? Peek(string worldId)
        => !string.IsNullOrEmpty(worldId) && Records.TryGetValue(worldId, out var record) ? record.World : null;

    // the record whatever its age, asked for only when there is none at all. a card needs no fresher one
    internal static PublishedWorldInfo? Known(string worldId)
        => Peek(worldId) is { } held ? held : RefusalOf(worldId) == null ? Cached(worldId) : null;

    // the service's reason for having no record, null when it gave none
    internal static string? RefusalOf(string worldId)
        => !string.IsNullOrEmpty(worldId) && Records.TryGetValue(worldId, out var record) ? record.Error : null;

    internal static void Remember(PublishedWorldInfo? world)
    {
        if (world == null || string.IsNullOrEmpty(world.Id))
            return;
        Records[world.Id] = (world, null, DateTime.UtcNow);
        PublishedWorldLookup.Remember(world);
    }

    private static void RememberAll(IEnumerable<PublishedWorldInfo>? worlds)
    {
        if (worlds == null)
            return;
        foreach (var world in worlds)
            Remember(world);
        Bump();
    }

    private static void ForgetRecords()
    {
        Records.Clear();
        AskedAt.Clear();
    }

    private static bool LiveFits(string worldId, WorldQuery query)
    {
        foreach (var session in LiveOf(worldId).Sessions)
        {
            if (session.IsOpenHere)
                continue;
            if ((!query.WithFriends || session.Friends.Count > 0) && (!query.WithSpace || session.HasSpace))
                return true;
        }
        return false;
    }

    // worlds with people in them now, read from the live list, then their records. the search filters apply to the
    // records, so a page can hold fewer than asked
    private static async Task<WorldPage> BusiestPageAsync(WorldQuery query, int page, int size)
    {
        var busy = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var session in Snapshot())
        {
            if (!session.Published || (query.WithFriends && session.Friends.Count == 0) || (query.WithSpace && !session.HasSpace))
                continue;
            busy[session.WorldId] = busy.GetValueOrDefault(session.WorldId) + session.People;
        }
        var ids = busy.OrderByDescending(p => p.Value).ThenBy(p => p.Key, StringComparer.Ordinal).Select(p => p.Key).Take(BusiestReach).ToList();
        var answers = await Task.WhenAll(ids.Select(id => GetWorldAsync(id))).ConfigureAwait(false);
        var text = query.Text?.Trim();
        var categories = (query.Categories ?? Array.Empty<string>()).Select(WorldTags.Normalize).Where(t => t != null).ToList();
        var hide = WorldLabels.Clean(query.HideLabels);
        var kept = new List<PublishedWorldInfo>();
        foreach (var answer in answers)
        {
            var world = answer.World;
            if (world == null)
                continue;
            if (!string.IsNullOrEmpty(text) && !(Contains(world.Name, text) || Contains(world.Description, text) || Contains(world.OwnerName, text)
                    || world.Tags.Any(t => string.Equals(t, WorldTags.Normalize(text), StringComparison.Ordinal))))
                continue;
            if (categories.Any(c => !world.Tags.Contains(c!)))
                continue;
            if (hide.Any(world.Labels.Contains))
                continue;
            if (query.StandaloneOnly && world.Platform != WorldPlatforms.Standalone)
                continue;
            if (!string.IsNullOrEmpty(query.Creator) && !string.Equals(world.OwnerId, query.Creator, StringComparison.Ordinal))
                continue;
            if (query.Featured is bool featured && world.Featured != featured)
                continue;
            kept.Add(world);
        }
        return new WorldPage { Items = kept.Skip((page - 1) * size).Take(size).ToList(), Total = kept.Count, Page = page, PageSize = size };
    }

    private static bool Contains(string? value, string text) => !string.IsNullOrEmpty(value) && value.Contains(text, StringComparison.OrdinalIgnoreCase);
}
