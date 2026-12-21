// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO.Compression;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Persistence;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Packages;

// a package standing in for the cloud. the packer hands files over the way it uploads a save and they land in the
// archive under their hash
internal sealed class PackageStore : ICloudUploadSink
{
    public const string FilesFolder = "files/";

    private readonly ZipArchive _archive;
    private readonly SemaphoreSlim _one = new(1, 1);
    private readonly Dictionary<string, long> _held = new(StringComparer.Ordinal);
    private readonly Action<int>? _stored;

    public IReadOnlyDictionary<string, long> Held => _held;

    public PackageStore(ZipArchive archive, Action<int>? stored)
    {
        _archive = archive;
        _stored = stored;
    }

    public async Task<(string? Hash, string? Error)> StoreAsync(byte[] bytes, string extension, CancellationToken ct)
    {
        var hash = ContentHash.FromBytes(bytes);
        int count;
        await _one.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_held.ContainsKey(hash))
                return (hash, null);
            await WriteAsync(_archive, FilesFolder + hash, bytes, LevelFor(extension), ct).ConfigureAwait(false);
            _held[hash] = bytes.LongLength;
            count = _held.Count;
        }
        finally
        {
            _one.Release();
        }
        _stored?.Invoke(count);
        return (hash, null);
    }

    public static async Task WriteAsync(ZipArchive archive, string name, byte[] bytes, CompressionLevel level, CancellationToken ct)
    {
        await using var entry = archive.CreateEntry(name, level).Open();
        await entry.WriteAsync(bytes, ct).ConfigureAwait(false);
    }

    // pictures, sound and film are packed already, squeezing them again only costs time
    private static CompressionLevel LevelFor(string extension)
        => CloudAssetPacker.TypeOf(extension) is "texture" or "audio" || extension.ToLowerInvariant() is ".mp4" or ".webm" or ".mkv" or ".ogv" or ".mov"
            ? CompressionLevel.NoCompression
            : CompressionLevel.Fastest;

    public Task<IReadOnlyList<string>?> ListVariantsAsync(string baseHash, CancellationToken ct) => Task.FromResult<IReadOnlyList<string>?>(null);

    public Task<(bool Ok, int Status, string? Error)> RegisterVariantAsync(string baseHash, string variantId, string resultHash, long size,
        CancellationToken ct) => Task.FromResult<(bool, int, string?)>((false, 0, null));
}
