// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Net;
using System.Text.Json.Serialization;

namespace Lumora.Nexus.Cloud.Cdn;

// what a host key swaps for, a short host token for the server's own identity linked to its owner - xlinka
public record HostTokenGrant
{
    [JsonPropertyName("token")] public string Token { get; init; } = "";
    [JsonPropertyName("expiresAt")] public DateTime ExpiresAt { get; init; }
    [JsonPropertyName("ownerId")] public string OwnerId { get; init; } = "";
    [JsonPropertyName("ownerName")] public string OwnerName { get; init; } = "";
    [JsonPropertyName("keyId")] public string KeyId { get; init; } = "";
    [JsonPropertyName("serverId")] public string ServerId { get; init; } = "";
    [JsonPropertyName("serverName")] public string ServerName { get; init; } = "";
    // the token's own login id, the join key is published under it - xlinka
    [JsonPropertyName("sessionId")] public string SessionId { get; init; } = "";
}

public enum HostKeyRefusal
{
    None,
    // nothing came back, offline, timed out or the service is down. worth trying again - xlinka
    Unreachable,
    // 401 on the swap itself, the key is wrong or revoked - xlinka
    BadKey,
    // 403 unverified - xlinka
    OwnerUnverified,
    // 403 not_supporter - xlinka
    OwnerNotSupporter,
    // 403 sanctioned - xlinka
    OwnerSanctioned,
    // 403 with a reason this build doesn't know - xlinka
    Forbidden,
    // 409, another host is live on this key - xlinka
    LiveElsewhere,
    // 200 that doesn't hold what the contract says - xlinka
    BadAnswer,
    // anything else the service said - xlinka
    Other,
}

public sealed record HostKeySignIn(HostKeyRefusal Refusal, HttpStatusCode Status, HostTokenGrant? Grant, string? Reason, int RetryAfterSeconds = 0)
{
    public bool Ok => Refusal == HostKeyRefusal.None && Grant != null;

    // a refusal that holds until someone changes something on the account or the key, trying again won't help - xlinka
    public bool Final => Refusal is HostKeyRefusal.BadKey or HostKeyRefusal.OwnerUnverified or HostKeyRefusal.OwnerNotSupporter
        or HostKeyRefusal.OwnerSanctioned or HostKeyRefusal.Forbidden;
}

// GET /api/host/friends, the owner's own lists. selfId is the owner - xlinka
public record HostFriends
{
    [JsonPropertyName("friends")] public System.Collections.Generic.List<string> Friends { get; init; } = new();
    [JsonPropertyName("blocked")] public System.Collections.Generic.List<string> Blocked { get; init; } = new();
    [JsonPropertyName("selfId")] public string SelfId { get; init; } = "";
}
