// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Text.Json.Serialization;

namespace Lumora.Core.Packages;

public sealed class PackageFileEntry
{
    [JsonPropertyName("hash")] public string Hash { get; set; } = "";
    [JsonPropertyName("ext")] public string Extension { get; set; } = "";
    [JsonPropertyName("size")] public long Size { get; set; }
}
