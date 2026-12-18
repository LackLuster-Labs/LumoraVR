// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Lumora.Nexus.Cloud.Cdn;

// hashes of this machine's identifiers, never the values. the server peppers and judges them, the game is never told
// what it made of them
public sealed class DeviceEvidence
{
    public int V { get; init; } = 1;
    public string Platform { get; init; } = "";
    public List<DeviceEvidenceTrait> Traits { get; init; } = new();
    public List<string> Hints { get; init; } = new();

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DeviceEvidenceTicket? Ticket { get; init; }
}

public sealed record DeviceEvidenceTrait(string Kind, string Hash);

// a store account proof the server checks with the store, hex
public sealed record DeviceEvidenceTicket(string Kind, string Data);

// a joiner's published key as the host gets it. Muted and Spectator come from a machine ban at that level
public sealed record JoinerKey(byte[]? Key, string? Refusal, IReadOnlyList<string> Devices, bool Muted, bool Spectator);

public sealed record MachineStanding
{
    [JsonPropertyName("mute")] public bool Mute { get; init; }
    [JsonPropertyName("spectator")] public bool Spectator { get; init; }
}

public sealed record DeviceChallenge
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("blob")] public string Blob { get; init; } = "";
}

// whether the account service runs device checks. Unknown until it answered, and after a network failure or a 5xx.
// an older service without the routes, or one with the feature switched off, answers Off
public enum DeviceServiceState
{
    Unknown,
    Off,
    Live,
}
