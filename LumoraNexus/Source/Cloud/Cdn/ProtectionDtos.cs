// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Lumora.Nexus.Cloud.Cdn;

public static class ProtectionRules
{
    public const int Equip = 1;
    public const int SaveCopy = 2;
    public const int Export = 4;
    public const int Inspect = 8;
    public const int All = Equip | SaveCopy | Export | Inspect;
    // market seals, the item id is a listing's. holders of its licence wear it and own holders save it
    public const int Licensed = 16;
    // own holders put their own parts in it
    public const int AddParts = 32;
    public const int Widest = All | Licensed | AddParts;
}

// GET /api/users/{id}/protection-keys. retired keys stay listed so their old seals still verify
public record ProtectionKeySet
{
    [JsonPropertyName("userId")] public string UserId { get; init; } = "";
    [JsonPropertyName("keys")] public List<ProtectionKey> Keys { get; init; } = new();
}

public record ProtectionKey
{
    [JsonPropertyName("keyId")] public string KeyId { get; init; } = "";
    // SPKI DER, base64
    [JsonPropertyName("publicKey")] public string PublicKey { get; init; } = "";
    [JsonPropertyName("createdAt")] public DateTime? CreatedAt { get; init; }
    [JsonPropertyName("retiredAt")] public DateTime? RetiredAt { get; init; }
}

// POST /api/protection/seal, the signed seal written onto the item
public record SealGrant
{
    [JsonPropertyName("ownerId")] public string OwnerId { get; init; } = "";
    [JsonPropertyName("keyId")] public string KeyId { get; init; } = "";
    [JsonPropertyName("itemId")] public string ItemId { get; init; } = "";
    [JsonPropertyName("rules")] public int Rules { get; init; }
    [JsonPropertyName("issuedAt")] public long IssuedAt { get; init; }
    [JsonPropertyName("signature")] public string Signature { get; init; } = "";
}
