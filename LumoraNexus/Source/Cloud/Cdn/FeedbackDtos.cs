// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Net;
using System.Text.Json.Serialization;

namespace Lumora.Nexus.Cloud.Cdn;

public static class FeedbackKinds
{
    public const string Bug = "bug";
    public const string Feature = "feature";
    public const string Proposal = "proposal";
    // never goes near the issue tracker, admins only
    public const string Security = "security";

    public static readonly IReadOnlyList<string> All = new[] { Bug, Feature, Proposal, Security };

    public static bool IsKind(string? kind) => kind is Bug or Feature or Proposal or Security;

    public static bool IsPublic(string? kind) => kind is Bug or Feature or Proposal;
}

public static class FeedbackFieldTypes
{
    public const string Textarea = "textarea";
    public const string Input = "input";
    public const string Dropdown = "dropdown";
    public const string Checkboxes = "checkboxes";
    // a note to show, nothing to fill
    public const string Markdown = "markdown";
}

// fields the game fills itself instead of asking
public static class FeedbackFills
{
    public const string Labels = "labels";
    public const string Version = "version";
    public const string Platforms = "platforms";
    public const string Logs = "logs";
    public const string Credits = "credits";
}

public static class FeedbackStates
{
    public const string Queued = "queued";
    public const string Held = "held";
    public const string Posted = "posted";
    public const string Failed = "failed";
    public const string Withdrawn = "withdrawn";
    public const string Dropped = "dropped";
    // security tickets only ever read received or handled
    public const string Received = "received";
    public const string Handled = "handled";

    // queued is the only state the bot moves on by itself, everything else waits on staff or is done
    public static bool StillPosting(string? state) => state == Queued;
}

public static class FeedbackPosting
{
    public const string Live = "live";
    // the poster isn't set up yet, tickets wait and the link turns up later
    public const string Queued = "queued";
}

// code on a 403
public static class FeedbackRefusalCodes
{
    public const string Unverified = "unverified";
    public const string Sanctioned = "sanctioned";
    public const string Blocked = "blocked";
}

// the only facts the service keeps, anything else is dropped there
public static class FeedbackFactKeys
{
    public const string Version = "version";
    public const string Os = "os";
    public const string Build = "build";
    public const string Platform = "platform";
    // x64 or arm64, what the game runs as
    public const string Arch = "arch";
    public const string Wine = "wine";
    public const string Mode = "mode";
    public const string Headset = "headset";
    public const string Cpu = "cpu";
    public const string Gpu = "gpu";
    public const string Driver = "driver";
    public const string Language = "language";

    public static readonly IReadOnlyList<string> All = new[] { Version, Os, Build, Platform, Arch, Wine, Mode, Headset, Cpu, Gpu, Driver, Language };
}

// the forms answer carries the live numbers, these stand in till it has been read
public static class FeedbackLimits
{
    public const int TitleMax = 120;
    public const int FieldMax = 6000;
    public const int FactMax = 200;
    public const int PicturesMax = 4;
    public const int PictureMaxBytes = 5 * 1024 * 1024;
    public const int LogsMax = 2;
    public const int LogMaxGzipBytes = 4 * 1024 * 1024;
    public const int LogMaxRawBytes = 20 * 1024 * 1024;
    public const string SessionLogName = "session.log.gz";
    public const string PreviousLogName = "previous.log.gz";
    public const string LogType = "application/gzip";
    public const int PerWindow = 3;
    public const int WindowMinutes = 20;
}

public record FeedbackForms
{
    [JsonPropertyName("kinds")] public List<FeedbackKind> Kinds { get; init; } = new();
    // offered ones only, staff hide the rest
    [JsonPropertyName("labels")] public List<FeedbackLabel> Labels { get; init; } = new();
    [JsonPropertyName("limits")] public FeedbackWindow Limits { get; init; } = new();
    [JsonPropertyName("pictures")] public FeedbackPictureRules Pictures { get; init; } = new();
    [JsonPropertyName("logs")] public FeedbackLogRules Logs { get; init; } = new();
    [JsonPropertyName("posting")] public string Posting { get; init; } = FeedbackPosting.Live;
    // this account's tickets wait for a moderator before they go public
    [JsonPropertyName("held")] public bool Held { get; init; }

    public FeedbackKind? Kind(string? id) => Kinds.Find(kind => string.Equals(kind.Id, id, StringComparison.Ordinal));
}

public record FeedbackKind
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("description")] public string Description { get; init; } = "";
    // "Bug", "Feature" or none
    [JsonPropertyName("issueType")] public string? IssueType { get; init; }
    [JsonPropertyName("fields")] public List<FeedbackField> Fields { get; init; } = new();
}

public record FeedbackField
{
    // template ids keep the case they came with, "Describe" is not "describe"
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("type")] public string Type { get; init; } = FeedbackFieldTypes.Textarea;
    [JsonPropertyName("label")] public string Label { get; init; } = "";
    [JsonPropertyName("description")] public string? Description { get; init; }
    [JsonPropertyName("placeholder")] public string? Placeholder { get; init; }
    // markdown text of a note field
    [JsonPropertyName("value")] public string? Value { get; init; }
    [JsonPropertyName("required")] public bool Required { get; init; }
    [JsonPropertyName("multiple")] public bool Multiple { get; init; }
    [JsonPropertyName("options")] public List<string>? Options { get; init; }
    [JsonPropertyName("fill")] public string? Fill { get; init; }
}

public record FeedbackLabel
{
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    // rrggbb, no hash
    [JsonPropertyName("color")] public string Color { get; init; } = "";
    [JsonPropertyName("description")] public string Description { get; init; } = "";
}

public record FeedbackWindow
{
    [JsonPropertyName("perWindow")] public int PerWindow { get; init; } = FeedbackLimits.PerWindow;
    [JsonPropertyName("windowMinutes")] public int WindowMinutes { get; init; } = FeedbackLimits.WindowMinutes;
    [JsonPropertyName("remaining")] public int Remaining { get; init; } = FeedbackLimits.PerWindow;
    // null while nothing counts against the window
    [JsonPropertyName("resetAt")] public DateTime? ResetAt { get; init; }
}

public record FeedbackPictureRules
{
    [JsonPropertyName("max")] public int Max { get; init; } = FeedbackLimits.PicturesMax;
    [JsonPropertyName("maxBytes")] public int MaxBytes { get; init; } = FeedbackLimits.PictureMaxBytes;
}

public record FeedbackLogRules
{
    [JsonPropertyName("max")] public int Max { get; init; } = FeedbackLimits.LogsMax;
    [JsonPropertyName("maxGzipBytes")] public int MaxGzipBytes { get; init; } = FeedbackLimits.LogMaxGzipBytes;
    [JsonPropertyName("maxRawBytes")] public int MaxRawBytes { get; init; } = FeedbackLimits.LogMaxRawBytes;
}

// a log already blanked and gzipped, or a picture already written out again, on this machine
public sealed record FeedbackFile(byte[] Bytes, string ContentType, string FileName);

public sealed class FeedbackSubmission
{
    public required string Kind { get; init; }
    public required string Title { get; init; }
    // text fields by template id
    public IReadOnlyDictionary<string, string> Texts { get; init; } = new Dictionary<string, string>();
    // dropdown and tick picks by template id
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Picks { get; init; } = new Dictionary<string, IReadOnlyList<string>>();
    public IReadOnlyDictionary<string, string> Facts { get; init; } = new Dictionary<string, string>();
    // the account name in the credits field
    public bool Credit { get; init; }
    public IReadOnlyList<FeedbackFile> Logs { get; init; } = Array.Empty<FeedbackFile>();
    public IReadOnlyList<FeedbackFile> Pictures { get; init; } = Array.Empty<FeedbackFile>();
}

public record FeedbackReceipt
{
    // F- and 12 base32
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("state")] public string State { get; init; } = FeedbackStates.Queued;
    [JsonPropertyName("remaining")] public int Remaining { get; init; }
    [JsonPropertyName("resetAt")] public DateTime? ResetAt { get; init; }
}

public record FeedbackTicket
{
    [JsonPropertyName("id")] public string Id { get; init; } = "";
    [JsonPropertyName("kind")] public string Kind { get; init; } = "";
    [JsonPropertyName("state")] public string State { get; init; } = FeedbackStates.Queued;
    [JsonPropertyName("issueNumber")] public int? IssueNumber { get; init; }
    // never set on a security ticket
    [JsonPropertyName("issueUrl")] public string? IssueUrl { get; init; }
}

public enum FeedbackRefusal
{
    None,
    SignedOut,
    Unverified,
    Sanctioned,
    Blocked,
    // a 403 with a code this build doesn't know
    Forbidden,
    TooMany,
    Invalid,
    TooLarge,
    Offline,
    Failed,
}

public sealed record FeedbackSendResult
{
    public FeedbackReceipt? Receipt { get; init; }
    public FeedbackRefusal Refusal { get; init; }
    public HttpStatusCode Status { get; init; }
    // the service's own words, for the log. the panel says its own thing per refusal
    public string? Message { get; init; }
    // the field a 400 refused, when it names one
    public string? Field { get; init; }
    public string? Code { get; init; }
    // when a 429 lifts
    public DateTime? RetryAt { get; init; }

    public bool Sent => Refusal == FeedbackRefusal.None && Receipt != null;
}
