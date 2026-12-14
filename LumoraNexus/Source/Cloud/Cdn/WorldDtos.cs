// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Lumora.Nexus.Cloud.Cdn;

public static class WorldVisibility
{
    public const string Private = "Private";
    public const string Unlisted = "Unlisted";
    public const string Listed = "Listed";
}

public static class WorldSorts
{
    public const string New = "new";
    public const string Updated = "updated";
    public const string Popular = "popular";
    public const string Random = "random";
}

public record PublishedWorldInfo
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("ownerSide")] public bool OwnerSide { get; init; }
    [JsonPropertyName("canEdit")] public bool CanEdit { get; init; }
    [JsonPropertyName("canCopy")] public bool CanCopy { get; init; }
    [JsonPropertyName("ownerId")] public string OwnerId { get; init; } = "";
    [JsonPropertyName("ownerName")] public string? OwnerName { get; init; }
    [JsonPropertyName("ownerIsGroup")] public bool OwnerIsGroup { get; init; }
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("description")] public string Description { get; init; } = "";
    [JsonPropertyName("tags")] public List<string> Tags { get; init; } = new();
    [JsonPropertyName("systemTags")] public List<string> SystemTags { get; init; } = new();
    [JsonPropertyName("thumbnailHash")] public string? ThumbnailHash { get; init; }
    [JsonPropertyName("visibility")] public string Visibility { get; init; } = WorldVisibility.Private;
    [JsonPropertyName("mature")] public bool Mature { get; init; }
    [JsonPropertyName("allowCopies")] public bool AllowCopies { get; init; }
    [JsonPropertyName("modeLock")] public string? ModeLock { get; init; }
    [JsonPropertyName("featured")] public bool Featured { get; init; }
    [JsonPropertyName("visits")] public long Visits { get; init; }
    // content labels the creator picked at publish (WorldLabels ids), never used to hide a world on its own
    [JsonPropertyName("labels")] public List<string> Labels { get; init; } = new();
    // "" unknown, "standalone" works on standalone, "pc" PC only
    [JsonPropertyName("platform")] public string Platform { get; init; } = "";
    [JsonPropertyName("likes")] public long Likes { get; init; }
    // this account likes it
    [JsonPropertyName("liked")] public bool Liked { get; init; }
    [JsonPropertyName("moderation")] public string? Moderation { get; init; }
    [JsonPropertyName("hiddenReason")] public string? HiddenReason { get; init; }
    [JsonPropertyName("createdAt")] public DateTime CreatedAt { get; init; }
    [JsonPropertyName("updatedAt")] public DateTime UpdatedAt { get; init; }
    [JsonPropertyName("firstPublishedAt")] public DateTime? FirstPublishedAt { get; init; }
    [JsonPropertyName("version")] public PublishedWorldVersion? Version { get; init; }
    [JsonPropertyName("unchanged")] public bool Unchanged { get; init; }
}

public record PublishedWorldVersion
{
    [JsonPropertyName("number")] public int Number { get; init; }
    [JsonPropertyName("fileHash")] public string FileHash { get; init; } = "";
    [JsonPropertyName("fileBytes")] public long FileBytes { get; init; }
    [JsonPropertyName("totalBytes")] public long TotalBytes { get; init; }
    [JsonPropertyName("mode")] public string? Mode { get; init; }
    [JsonPropertyName("sourceItemId")] public string? SourceItemId { get; init; }
    [JsonPropertyName("createdAt")] public DateTime CreatedAt { get; init; }
}

public record PublishedWorldPage
{
    [JsonPropertyName("total")] public long Total { get; init; }
    [JsonPropertyName("page")] public int Page { get; init; }
    [JsonPropertyName("pageSize")] public int PageSize { get; init; }
    [JsonPropertyName("seed")] public string? Seed { get; init; }
    [JsonPropertyName("items")] public List<PublishedWorldInfo> Items { get; init; } = new();
    // a saved list's worlds that went away or that this account can't open
    [JsonPropertyName("unavailable")] public List<string> Unavailable { get; init; } = new();
}

// Carries the version to load and the ticket used to list its hosted session. - xlinka
public record PublishedWorldHostTicket
{
    [JsonPropertyName("world")] public PublishedWorldInfo? World { get; init; }
    [JsonPropertyName("ticket")] public string Ticket { get; init; } = "";
    [JsonPropertyName("expiresAt")] public DateTime ExpiresAt { get; init; }
}

public record WorldTagRules
{
    [JsonPropertyName("categories")] public List<string> Categories { get; init; } = new();
    [JsonPropertyName("maxTags")] public int MaxTags { get; init; }
    [JsonPropertyName("maxLength")] public int MaxLength { get; init; }
    // tags that set a world's mature flag
    [JsonPropertyName("matureWords")] public List<string> MatureWords { get; init; } = new();
    [JsonPropertyName("labels")] public List<string> Labels { get; init; } = new();
    [JsonPropertyName("platforms")] public List<string> Platforms { get; init; } = new();
}

// publish, or an edit when ItemId is null. only set fields are sent
public record PublishedWorldDraft
{
    public string? ItemId { get; init; }
    public string? Name { get; init; }
    public string? Description { get; init; }
    public IReadOnlyList<string>? Tags { get; init; }
    public string? ThumbnailHash { get; init; }
    public string? Visibility { get; init; }
    public bool? Mature { get; init; }
    public bool? AllowCopies { get; init; }
    public string? ModeLock { get; init; }
    // empty clears them
    public IReadOnlyList<string>? Labels { get; init; }
    // "" clears it
    public string? Platform { get; init; }
}

// tags may include the reserved mode: and group: ones. Mature is exclude, include or only
public record PublishedWorldSearch
{
    public IReadOnlyList<string>? Required { get; init; }
    public IReadOnlyList<string>? Optional { get; init; }
    public IReadOnlyList<string>? Excluded { get; init; }
    public string? Text { get; init; }
    public string? Owner { get; init; }
    // part of a creator's name, account or group
    public string? Creator { get; init; }
    public bool? Featured { get; init; }
    public string? Mature { get; init; }
    public string Sort { get; init; } = WorldSorts.New;
    public string? Seed { get; init; }
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 30;
}

// a named list of saved worlds, newest world first
public record WorldListInfo
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("count")] public int Count { get; init; }
    [JsonPropertyName("worldIds")] public List<string> WorldIds { get; init; } = new();
    [JsonPropertyName("createdAt")] public DateTime CreatedAt { get; init; }
    [JsonPropertyName("updatedAt")] public DateTime UpdatedAt { get; init; }
}

public record WorldListsReply
{
    [JsonPropertyName("lists")] public List<WorldListInfo> Lists { get; init; } = new();
    [JsonPropertyName("maxLists")] public int MaxLists { get; init; }
    [JsonPropertyName("maxWorlds")] public int MaxWorlds { get; init; }
}

// a place this account was, newest first. World is set while it is published and still visible to the account
public record RecentVisitInfo
{
    [JsonPropertyName("key")] public string Key { get; init; } = "";
    [JsonPropertyName("worldId")] public string? WorldId { get; init; }
    [JsonPropertyName("sessionId")] public string? SessionId { get; init; }
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("hostName")] public string? HostName { get; init; }
    [JsonPropertyName("hostUserId")] public string? HostUserId { get; init; }
    [JsonPropertyName("thumbnailHash")] public string? ThumbnailHash { get; init; }
    [JsonPropertyName("visitedAt")] public DateTime VisitedAt { get; init; }
    [JsonPropertyName("world")] public PublishedWorldInfo? World { get; init; }
}

public record RecentsReply
{
    [JsonPropertyName("items")] public List<RecentVisitInfo> Items { get; init; } = new();
}

// counted = the visit went into the world's numbers
public record RecentRecordReply
{
    [JsonPropertyName("entry")] public RecentVisitInfo? Entry { get; init; }
    [JsonPropertyName("counted")] public bool Counted { get; init; }
}

public record RecentVisitDraft
{
    [JsonPropertyName("worldId")] public string? WorldId { get; init; }
    [JsonPropertyName("sessionId")] public string? SessionId { get; init; }
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("hostName")] public string? HostName { get; init; }
    [JsonPropertyName("hostUserId")] public string? HostUserId { get; init; }
    [JsonPropertyName("thumbnailHash")] public string? ThumbnailHash { get; init; }
}

public record WorldLikeInfo
{
    [JsonPropertyName("likes")] public long Likes { get; init; }
    [JsonPropertyName("liked")] public bool Liked { get; init; }
}
