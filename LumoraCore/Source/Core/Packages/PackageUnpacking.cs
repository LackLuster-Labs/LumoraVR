// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Assets;
using Lumora.Core.Persistence;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Packages;

// puts a packages files in the local store and points the tree at them
internal sealed class PackageUnpacking
{
    private readonly ZipArchive _archive;
    private readonly LocalDB _db;
    private readonly IProgress<float>? _progress;
    private readonly Dictionary<string, PackageFileEntry> _listed = new(StringComparer.Ordinal);
    // null while one is being read, a script naming itself ends there
    private readonly Dictionary<string, string?> _homes = new(StringComparer.Ordinal);
    private readonly long _total;
    private long _done;

    public PackageUnpacking(ZipArchive archive, LocalDB db, PackageManifest manifest, IProgress<float>? progress)
    {
        _archive = archive;
        _db = db;
        _progress = progress;
        foreach (var file in manifest.Files)
        {
            if (!IsHash(file.Hash) || file.Size < 0 || !_listed.TryAdd(file.Hash, file))
                throw new PackageException(PackageLocale.Damaged);
            _total += file.Size;
        }
    }

    public async Task KeepAllAsync(DataTreeDictionary tree, CancellationToken ct)
    {
        foreach (var hash in _listed.Keys)
            await HomeAsync(hash, ct).ConfigureAwait(false);
        await _db.SaveRecordsAsync().ConfigureAwait(false);
        CloudAssetPacker.Rehome(tree, hash => _homes.TryGetValue(hash, out var home) ? home : null);
    }

    private async Task<string?> HomeAsync(string hash, CancellationToken ct)
    {
        if (_homes.TryGetValue(hash, out var known))
            return known;
        if (!_listed.TryGetValue(hash, out var file))
            return null;
        _homes[hash] = null;
        ct.ThrowIfCancellationRequested();
        bool script = string.Equals(file.Extension, ScriptGraphAsset.Extension, StringComparison.OrdinalIgnoreCase);
        string? home = script ? null : _db.UriForHash(hash);
        if (home != null)
        {
            _db.Keep(home);
        }
        else
        {
            var bytes = await ReadAsync(_archive, PackageStore.FilesFolder + hash, file.Size, ct).ConfigureAwait(false);
            if (ContentHash.FromBytes(bytes) != hash)
                throw new PackageException(PackageLocale.Damaged);
            if (script && await CloudAssetPacker.RehomeScriptAsync(bytes, inner => HomeAsync(inner, ct)).ConfigureAwait(false) is { } moved)
                bytes = moved;
            home = await _db.SaveAssetAsync(bytes, ExtensionOf(file.Extension), writeIndex: false).ConfigureAwait(false)
                ?? throw new PackageException(PackageLocale.NoRoom);
        }
        _homes[hash] = home;
        _done += file.Size;
        _progress?.Report(_total == 0 ? 1f : (float)((double)_done / _total));
        return home;
    }

    // never more than the listing said, whatever the archive claims it unpacks to
    public static async Task<byte[]> ReadAsync(ZipArchive archive, string name, long limit, CancellationToken ct)
    {
        var entry = archive.GetEntry(name) ?? throw new InvalidDataException($"no {name}");
        if (entry.Length > limit || entry.Length > Array.MaxLength)
            throw new InvalidDataException($"{name} is bigger than it should be");
        var bytes = new byte[entry.Length];
        await using var stream = entry.Open();
        await stream.ReadExactlyAsync(bytes, ct).ConfigureAwait(false);
        return bytes;
    }

    private static bool IsHash(string? text)
    {
        if (text is not { Length: 64 })
            return false;
        foreach (char c in text)
        {
            if (c is not (>= '0' and <= '9' or >= 'a' and <= 'f'))
                return false;
        }
        return true;
    }

    private static string ExtensionOf(string? listed)
    {
        if (listed is not { Length: > 1 and <= 16 } || listed[0] != '.')
            return ".bin";
        for (int i = 1; i < listed.Length; i++)
        {
            if (!char.IsAsciiLetterOrDigit(listed[i]))
                return ".bin";
        }
        return listed.ToLowerInvariant();
    }
}
