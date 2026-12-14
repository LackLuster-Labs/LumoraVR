// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;

namespace Lumora.Nexus.Cloud.Cdn;

// POST /api/reports category values, in form order
public static class ReportCategories
{
    public const string Harassment = "harassment";
    public const string Hate = "hate";
    public const string Sexual = "sexual";
    public const string Underage = "underage";
    public const string Impersonation = "impersonation";
    public const string Cheating = "cheating";
    public const string Spam = "spam";
    public const string SelfHarm = "self-harm";
    public const string Other = "other";

    public static readonly IReadOnlyList<string> All = new[]
    {
        Harassment, Hate, Sexual, Underage, Impersonation, Cheating, Spam, SelfHarm, Other,
    };
}

public static class ReportLimits
{
    public const int ReasonMax = 2000;
    // service limit is 5 MB. decimal megabytes so it passes whichever bloody MB the service means
    public const int ImageMaxBytes = 5_000_000;
}

// multipart report on another account. WorldName and SessionId only when the reporter is in a session
// Image only with its type (image/png, image/jpeg or image/webp)
public sealed class ReportSubmission
{
    public required string TargetUserId { get; init; }
    public required string Category { get; init; }
    public required string Reason { get; init; }
    public string? WorldName { get; init; }
    public string? SessionId { get; init; }
    public byte[]? Image { get; init; }
    public string? ImageType { get; init; }
    public string? ImageName { get; init; }
}

public sealed class ReportReceipt
{
    public string ReportId { get; set; } = string.Empty;
}
