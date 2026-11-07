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
}

// tags may include the reserved mode: and group: ones. Mature is exclude, include or only
public record PublishedWorldSearch
{
    public IReadOnlyList<string>? Required { get; init; }
    public IReadOnlyList<string>? Optional { get; init; }
    public IReadOnlyList<string>? Excluded { get; init; }
    public string? Text { get; init; }
    public string? Owner { get; init; }
    public bool? Featured { get; init; }
    public string? Mature { get; init; }
    public string Sort { get; init; } = WorldSorts.New;
    public string? Seed { get; init; }
    public int Page { get; init; } = 1;
    public int PageSize { get; init; } = 30;
}
