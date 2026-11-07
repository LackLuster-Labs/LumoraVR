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
        return body;
    }
}
