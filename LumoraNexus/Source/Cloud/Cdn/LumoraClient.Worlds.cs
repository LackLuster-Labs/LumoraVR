// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Lumora.Nexus.Cloud.Cdn;

// published worlds on the content service. refusals come back in Error: "email_not_verified", "quota", "blocked",
// "needs-admin", "read-only", "locked", "no-storage", "not-a-world", "not-uploaded", "removed" (410 for a deleted
// world),
// "age_not_verified", or for tags "bad-tag", "reserved-tag", "too-many-tags"
public sealed partial class LumoraClient
{
    private static string WorldsRoot => $"{ServiceConfig.Current.ContentBase}/api/worlds";

    private static string WorldRoute(string worldId) => $"{WorldsRoot}/{Uri.EscapeDataString(worldId)}";

    private Task<ApiResponse<T>> WorldCall<T>(HttpMethod method, string url, object? payload = null)
        => SendAsync<T>(_api, method, url, payload == null ? null : CreateJsonContent(payload), auth: true, CancellationToken.None);

    public Task<ApiResponse<PublishedWorldInfo>> PublishWorld(PublishedWorldDraft draft)
        => WorldCall<PublishedWorldInfo>(HttpMethod.Post, WorldsRoot, Body(draft));

    public Task<ApiResponse<PublishedWorldInfo>> UpdatePublishedWorld(string worldId, string? itemId = null)
        => WorldCall<PublishedWorldInfo>(HttpMethod.Post, $"{WorldRoute(worldId)}/update", new { itemId });

    public Task<ApiResponse<PublishedWorldInfo>> EditPublishedWorld(string worldId, PublishedWorldDraft draft)
        => WorldCall<PublishedWorldInfo>(HttpMethod.Patch, WorldRoute(worldId), Body(draft));

    public Task<ApiResponse<PublishedWorldInfo>> SetPublishedWorldVisibility(string worldId, string visibility)
        => WorldCall<PublishedWorldInfo>(HttpMethod.Put, $"{WorldRoute(worldId)}/visibility", new { visibility });

    public Task<ApiResponse<PublishedWorldInfo>> UnlistPublishedWorld(string worldId)
        => WorldCall<PublishedWorldInfo>(HttpMethod.Post, $"{WorldRoute(worldId)}/unlist");

    public Task<ApiResponse<JsonElement>> DeletePublishedWorld(string worldId)
        => WorldCall<JsonElement>(HttpMethod.Delete, WorldRoute(worldId));

    public Task<ApiResponse<PublishedWorldInfo>> GetPublishedWorld(string worldId)
        => WorldCall<PublishedWorldInfo>(HttpMethod.Get, WorldRoute(worldId));

    // groups=true also returns worlds of every group this account can edit in
    public Task<ApiResponse<PublishedWorldPage>> GetMyPublishedWorlds(int page = 1, int pageSize = 30, bool groups = false)
        => WorldCall<PublishedWorldPage>(HttpMethod.Get, $"{WorldsRoot}/mine?page={page}&pageSize={pageSize}{(groups ? "&groups=true" : "")}");

    public Task<ApiResponse<PublishedWorldPage>> GetPublishedWorldsFromItem(string itemId)
        => WorldCall<PublishedWorldPage>(HttpMethod.Get, $"{WorldsRoot}/from-item/{Uri.EscapeDataString(itemId)}");

    public Task<ApiResponse<PublishedWorldPage>> GetGroupPublishedWorlds(string groupId, int page = 1, int pageSize = 30)
        => WorldCall<PublishedWorldPage>(HttpMethod.Get, $"{WorldsRoot}/groups/{Uri.EscapeDataString(groupId)}?page={page}&pageSize={pageSize}");

    public Task<ApiResponse<PublishedWorldPage>> SearchPublishedWorlds(PublishedWorldSearch search)
    {
        var query = new List<string> { $"sort={Uri.EscapeDataString(search.Sort)}", $"page={search.Page}", $"pageSize={search.PageSize}" };
        void Add(string key, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
                query.Add($"{key}={Uri.EscapeDataString(value)}");
        }
        foreach (var tag in search.Required ?? Array.Empty<string>())
            Add("required", tag);
        foreach (var tag in search.Optional ?? Array.Empty<string>())
            Add("optional", tag);
        foreach (var tag in search.Excluded ?? Array.Empty<string>())
            Add("excluded", tag);
        Add("text", search.Text);
        Add("owner", search.Owner);
        Add("creator", search.Creator);
        Add("mature", search.Mature);
        Add("seed", search.Seed);
        if (search.Featured != null)
            query.Add($"featured={(search.Featured.Value ? "true" : "false")}");
        return WorldCall<PublishedWorldPage>(HttpMethod.Get, $"{WorldsRoot}/search?{string.Join('&', query)}");
    }

    public Task<ApiResponse<WorldTagRules>> GetWorldTagRules() => WorldCall<WorldTagRules>(HttpMethod.Get, $"{WorldsRoot}/tags");

    // reports stay open for staff. a repeat report of the same world by the same account is a no-op
    public Task<ApiResponse<JsonElement>> ReportPublishedWorld(string worldId, string category, string reason)
        => WorldCall<JsonElement>(HttpMethod.Post, $"{WorldRoute(worldId)}/report", new { category, reason });

    // the ticket hosting a published world needs
    public Task<ApiResponse<PublishedWorldHostTicket>> GetPublishedWorldHostTicket(string worldId)
        => WorldCall<PublishedWorldHostTicket>(HttpMethod.Post, $"{WorldRoute(worldId)}/host");

    // likes are one per account, a repeat changes nothing
    public Task<ApiResponse<WorldLikeInfo>> SetWorldLiked(string worldId, bool liked)
        => WorldCall<WorldLikeInfo>(liked ? HttpMethod.Post : HttpMethod.Delete, $"{WorldRoute(worldId)}/like");

    // SAVED LISTS, this account's own

    private static string ListsRoot => $"{WorldsRoot}/lists";

    private static string ListRoute(string listId) => $"{ListsRoot}/{Uri.EscapeDataString(listId)}";

    public Task<ApiResponse<WorldListsReply>> GetWorldLists() => WorldCall<WorldListsReply>(HttpMethod.Get, ListsRoot);

    public Task<ApiResponse<WorldListInfo>> CreateWorldList(string name) => WorldCall<WorldListInfo>(HttpMethod.Post, ListsRoot, new { name });

    public Task<ApiResponse<WorldListInfo>> RenameWorldList(string listId, string name) => WorldCall<WorldListInfo>(HttpMethod.Patch, ListRoute(listId), new { name });

    public Task<ApiResponse<JsonElement>> DeleteWorldList(string listId) => WorldCall<JsonElement>(HttpMethod.Delete, ListRoute(listId));

    public Task<ApiResponse<WorldListInfo>> AddToWorldList(string listId, string worldId)
        => WorldCall<WorldListInfo>(HttpMethod.Put, $"{ListRoute(listId)}/worlds/{Uri.EscapeDataString(worldId)}");

    public Task<ApiResponse<WorldListInfo>> RemoveFromWorldList(string listId, string worldId)
        => WorldCall<WorldListInfo>(HttpMethod.Delete, $"{ListRoute(listId)}/worlds/{Uri.EscapeDataString(worldId)}");

    public Task<ApiResponse<PublishedWorldPage>> GetWorldListWorlds(string listId, int page = 1, int pageSize = 30)
        => WorldCall<PublishedWorldPage>(HttpMethod.Get, $"{ListRoute(listId)}/worlds?page={page}&pageSize={pageSize}");

    // RECENTLY VISITED, the last 50, this account's own

    private static string RecentsRoot => $"{WorldsRoot}/recents";

    public Task<ApiResponse<RecentsReply>> GetRecentVisits() => WorldCall<RecentsReply>(HttpMethod.Get, RecentsRoot);

    // a published world's entry also counts a visit, once a day per account and never for its own side
    public Task<ApiResponse<RecentRecordReply>> RecordRecentVisit(RecentVisitDraft visit) => WorldCall<RecentRecordReply>(HttpMethod.Post, RecentsRoot, visit);

    public Task<ApiResponse<JsonElement>> ForgetRecentVisit(string key) => WorldCall<JsonElement>(HttpMethod.Delete, $"{RecentsRoot}/{Uri.EscapeDataString(key)}");

    public Task<ApiResponse<JsonElement>> ClearRecentVisits() => WorldCall<JsonElement>(HttpMethod.Delete, RecentsRoot);

    // only set fields are sent, the service leaves unsent ones unchanged
    private static Dictionary<string, object?> Body(PublishedWorldDraft draft)
    {
        var body = new Dictionary<string, object?>();
        void Set(string key, object? value)
        {
            if (value != null)
                body[key] = value;
        }
        Set("itemId", draft.ItemId);
        Set("name", draft.Name);
        Set("description", draft.Description);
        Set("tags", draft.Tags?.ToList());
        Set("thumbnailHash", draft.ThumbnailHash);
        Set("visibility", draft.Visibility);
        Set("mature", draft.Mature);
        Set("allowCopies", draft.AllowCopies);
        Set("modeLock", draft.ModeLock);
        Set("labels", draft.Labels?.ToList());
        Set("platform", draft.Platform);
        return body;
    }
}
