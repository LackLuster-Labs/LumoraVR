// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace Lumora.Nexus.Packages;

// the part of a package anyone can read, key or not. what it says is only for show, the signed manifest inside is
// what counts
public sealed class PackageCard
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("kind")] public string Kind { get; set; } = "";
    [JsonPropertyName("makerName")] public string MakerName { get; set; } = "";
    [JsonPropertyName("created")] public DateTime Created { get; set; }
    // bytes once unpacked
    [JsonPropertyName("size")] public long Size { get; set; }
    [JsonPropertyName("files")] public int Files { get; set; }
    [JsonPropertyName("picture")] public byte[]? Picture { get; set; }

    // an open package carries its content key here, a locked one only the wrapped copies
    [JsonPropertyName("open")] public byte[]? OpenKey { get; set; }
    [JsonPropertyName("salt")] public byte[]? Salt { get; set; }
    [JsonPropertyName("locks")] public List<byte[]>? Locks { get; set; }

    [JsonIgnore] public bool Locked => OpenKey == null;
}
