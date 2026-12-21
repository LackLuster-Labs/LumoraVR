// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Lumora.Nexus.Cloud.Cdn;

// one of the account's own server keys as the list gives it. never the key, only the start of it - xlinka
public record HostKeyInfo
{
    [JsonPropertyName("keyId")] public string KeyId { get; init; } = "";
    [JsonPropertyName("serverId")] public string ServerId { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    // lmh_ and the next four characters - xlinka
    [JsonPropertyName("prefix")] public string Prefix { get; init; } = "";
    [JsonPropertyName("createdAt")] public DateTime CreatedAt { get; init; }
    [JsonPropertyName("lastUsedAt")] public DateTime? LastUsedAt { get; init; }
    [JsonPropertyName("lastUsedIp")] public string? LastUsedIp { get; init; }
    [JsonPropertyName("revoked")] public bool Revoked { get; init; }
    // a server holds the key right now - xlinka
    [JsonPropertyName("live")] public bool Live { get; init; }
    // who counts as friends on its Friends servers, null is all the owner's friends - xlinka
    [JsonPropertyName("guestListId")] public string? GuestListId { get; init; }
}

// a named set of accounts the owner can pick for a key instead of all their friends, any account, up to 200 - xlinka
public record GuestListInfo
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("members")] public List<GuestListMember> Members { get; init; } = new();
    [JsonPropertyName("createdAt")] public DateTime CreatedAt { get; init; }
    [JsonPropertyName("updatedAt")] public DateTime UpdatedAt { get; init; }
}

public record GuestListMember
{
    // a U- id - xlinka
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";
}

// a new or reset key, the only answer that ever holds the key itself. shown once and dropped, and it prints without
// the key so a log line can't carry it - xlinka
public sealed record HostKeyIssued
{
    [JsonPropertyName("keyId")] public string KeyId { get; init; } = "";
    [JsonPropertyName("serverId")] public string ServerId { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("key")] public string Key { get; init; } = "";
    // a reset with a grace keeps the old key working until this, null when it stopped at once - xlinka
    [JsonPropertyName("previousValidUntil")] public DateTime? PreviousValidUntil { get; init; }

    public override string ToString() => $"HostKeyIssued {{ KeyId = {KeyId}, Name = {Name} }}";
}

// the signed in account's own roles, /api/staff/me answers that for anyone signed in. owner, admin and staff pass the
// host key tier, they and moderators pass the email check - xlinka
public record AccountRolesInfo
{
    [JsonPropertyName("roles")] public AccountRoles Roles { get; init; } = new();
}

public record AccountRoles
{
    [JsonPropertyName("owner")] public bool Owner { get; init; }
    [JsonPropertyName("admin")] public bool Admin { get; init; }
    [JsonPropertyName("moderator")] public bool Moderator { get; init; }
    [JsonPropertyName("staff")] public bool Staff { get; init; }
}
