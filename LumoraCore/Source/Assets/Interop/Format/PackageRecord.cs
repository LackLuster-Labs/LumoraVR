// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Lumora.Core.Assets.Interop;

// account ownership and cloud bookkeeping are not imported - xlinka
public sealed class PackageRecord
{
    // writers emit camelCase but older files are bloody PascalCase so match case-insensitively
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public string? RecordId { get; set; }
    public string? RecordType { get; set; }
    public string? Name { get; set; }
    public string? Description { get; set; }
    public string? AssetUri { get; set; }
    public string? ThumbnailUri { get; set; }
    public List<string>? Tags { get; set; }
    public List<PackageManifestEntry>? AssetManifest { get; set; }

    [JsonIgnore]
    public bool IsObject => string.Equals(RecordType, "object", System.StringComparison.OrdinalIgnoreCase);
}

public sealed class PackageManifestEntry
{
    public string? Hash { get; set; }
    public long Bytes { get; set; }
}
