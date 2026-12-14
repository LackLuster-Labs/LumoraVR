// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Text.Json.Serialization;

namespace Lumora.Nexus.Cloud.Cdn;

// a check made, url for a browser on this machine, shortUrl for the QR a phone scans
public record AgeCheckStart
{
    [JsonPropertyName("checkId")]
    public string CheckId { get; init; } = "";
    [JsonPropertyName("url")]
    public string Url { get; init; } = "";
    [JsonPropertyName("shortUrl")]
    public string ShortUrl { get; init; } = "";
    [JsonPropertyName("reused")]
    public bool Reused { get; init; }
}

// the newest check. State none, pending, passed, failed, revoked or expired, Reason the provider's own code
public record AgeCheckStatus
{
    [JsonPropertyName("state")]
    public string State { get; init; } = "none";
    [JsonPropertyName("reason")]
    public string? Reason { get; init; }
    // when a new check may start, null when it may now or only staff can allow it
    [JsonPropertyName("retryAt")]
    public DateTime? RetryAt { get; init; }
    [JsonPropertyName("locked")]
    public bool Locked { get; init; }
    [JsonPropertyName("verified")]
    public bool Verified { get; init; }
}

public static class AgeCheckCodes
{
    public const string None = "none";
    public const string Pending = "pending";
    public const string Passed = "passed";
    public const string Failed = "failed";
    public const string Revoked = "revoked";
    public const string Expired = "expired";

    public const string CriteriaNotMet = "age-criteria-not-met";
    public const string TooManyAttempts = "max-attempts-exceeded";
    public const string Fraud = "fraudulent-activity-detected";

    public const string EmailNotVerified = "email_not_verified";
    public const string AlreadyVerified = "already_verified";
    public const string TooManyStarts = "too_many_starts";
    public const string Locked = "age_check_locked";
    public const string NoPlace = "jurisdiction_unknown";
    public const string Unavailable = "age_check_unavailable";
}
