// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text.Json.Serialization;

namespace Lumora.Core.Packages;

// what a package holds. the maker's signature is over these exact bytes and every file is in here by its hash, so
// nothing inside can be swapped without it showing
public sealed class PackageManifest
{
    public const int CurrentFormat = 1;

    [JsonPropertyName("format")] public int Format { get; set; } = CurrentFormat;
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("kind")] public string Kind { get; set; } = "";
    [JsonPropertyName("maker")] public string Maker { get; set; } = "";
    [JsonPropertyName("makerName")] public string MakerName { get; set; } = "";
    [JsonPropertyName("locked")] public bool Locked { get; set; }
    [JsonPropertyName("created")] public DateTime Created { get; set; }
    [JsonPropertyName("object")] public string Object { get; set; } = "";
    [JsonPropertyName("objectSize")] public long ObjectSize { get; set; }
    [JsonPropertyName("files")] public List<PackageFileEntry> Files { get; set; } = new();

    // the id the service signs, 32 lowercase hex like any other
    public static string IdOf(ReadOnlySpan<byte> manifest)
    {
        Span<byte> hash = stackalloc byte[32];
        SHA256.HashData(manifest, hash);
        return Convert.ToHexString(hash[..16]).ToLowerInvariant();
    }
}
