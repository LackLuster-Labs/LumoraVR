// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Enumeration;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Lumora.Nexus.Storage;

namespace Lumora.Core.Assets;

// one flat folder of blobs this machine made for itself (compressed textures, LOD chains, built shapes)
// never transferred, deleting one only costs a rebuild the next time something wants it, so the budget may take any
// that nothing reached for this run
public sealed class CacheFolder
{
    public const string Gpu = "GpuCache";
    public const string MeshLod = "MeshLod";
    public const string Shapes = "Shapes";

    // used this recently = maybe another instance of the game has it open, left alone
    private static readonly TimeSpan RecentUse = TimeSpan.FromHours(2);
    // a temp file this old belongs to no running write here or in another instance
    private static readonly TimeSpan StaleTemp = TimeSpan.FromHours(1);
    private const string TempExtension = ".tmp";

    // true = this build reads the file. gets up to HeadBytes of its plaintext and the whole plaintext length
    public delegate bool FormatCheck(ReadOnlySpan<byte> head, long length);

    public const int HeadBytes = 4096;

    private static readonly ConcurrentDictionary<string, (string Tag, FormatCheck Current)> Formats = new(StringComparer.Ordinal);

    public string Name { get; }
    public string Path { get; }

    public CacheFolder(string name, string path)
    {
        Name = name;
        Path = path;
    }

    public static List<CacheFolder> Of(LocalDB db) => new()
    {
        new CacheFolder(Gpu, db.GetGpuCachePath()),
        new CacheFolder(MeshLod, db.GetMeshCachePath()),
        new CacheFolder(Shapes, db.GetShapeCachePath()),
    };

    // whoever writes a folder says what its current format looks like, the tag changes whenever that does
    public static void SetFormat(string folder, string tag, FormatCheck current) => Formats[folder] = (tag, current);

    public readonly record struct Blob(string Name, long Size, long WrittenTicks, bool Evictable);

    // every blob with size and write time, half-written temp files skipped and stale ones deleted on the way
    public async Task<List<Blob>> ListAsync(CachePace pace)
    {
        var blobs = new List<Blob>();
        var stale = new List<(string Name, long Size)>();
        if (!Directory.Exists(Path))
            return blobs;
        long now = DateTime.UtcNow.Ticks;
        long recent = now - RecentUse.Ticks;
        long staleBefore = now - StaleTemp.Ticks;
        long runStart = CacheUse.RunStartUtc.Ticks;
        try
        {
            var listing = new FileSystemEnumerable<(string Name, long Size, long Written)>(Path,
                static (ref FileSystemEntry entry) => (entry.FileName.ToString(), entry.Length, entry.LastWriteTimeUtc.UtcTicks),
                new EnumerationOptions { RecurseSubdirectories = false, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.Directory })
            {
                ShouldIncludePredicate = static (ref FileSystemEntry entry) => !entry.IsDirectory && entry.FileName.Length > 0,
            };
            foreach (var (name, size, written) in listing)
            {
                pace.Token.ThrowIfCancellationRequested();
                if (name.EndsWith(TempExtension, StringComparison.Ordinal))
                {
                    if (written < staleBefore)
                        stale.Add((name, size));
                    continue;
                }
                // the format ledger and anything else of ours that isn't a blob
                if (name[0] == '.')
                    continue;
                bool evictable = written < runStart && written < recent && !CacheUse.UsedThisRun(name);
                blobs.Add(new Blob(name, size, written, evictable));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        foreach (var (name, size) in stale)
        {
            try
            {
                File.Delete(System.IO.Path.Combine(Path, name));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            await pace.DeletedAsync(size).ConfigureAwait(false);
        }
        return blobs;
    }

    // true once it's gone. skips one used this run, written or used since it was listed, or open where that blocks a delete
    public bool TryDelete(Blob blob)
    {
        if (CacheUse.UsedThisRun(blob.Name))
            return false;
        var path = System.IO.Path.Combine(Path, blob.Name);
        try
        {
            // the listing's times can lag the file's own, only ever older
            var info = new FileInfo(path);
            if (!info.Exists)
                return true;
            if (info.LastWriteTimeUtc.Ticks > blob.WrittenTicks)
                return false;
            File.Delete(path);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    // reads the start of every older file the ledger hasn't seen, oldest first, deletes the ones this build would refuse
    // only ever survivors of the size trim, so a first run over a huge folder reads what stays, not what goes
    // stops at `until` (a stopwatch time) and carries on next trim, so a smaller cache size never waits behind it
    public async Task<(int Checked, int Dropped, long Bytes)> DropOldFormatsAsync(IReadOnlyList<Blob> blobs, CachePace pace, long until)
    {
        if (!Formats.TryGetValue(Name, out var format) || !Directory.Exists(Path))
            return (0, 0, 0);
        var ledger = CacheFormatLedger.For(Path, format.Tag);
        var present = new HashSet<string>(StringComparer.Ordinal);
        var unseen = new List<Blob>();
        int looked = 0, dropped = 0;
        long bytes = 0;
        foreach (var blob in blobs)
        {
            if (blob.WrittenTicks >= ledger.Since)
                continue;
            present.Add(blob.Name);
            if (blob.Evictable && !ledger.Has(blob.Name))
                unseen.Add(blob);
        }
        ledger.KeepOnly(present.Contains);
        unseen.Sort((a, b) => a.WrittenTicks.CompareTo(b.WrittenTicks));
        try
        {
            foreach (var blob in unseen)
            {
                pace.Token.ThrowIfCancellationRequested();
                if (Stopwatch.GetTimestamp() > until)
                    break;
                // reached for since the listing, its write time moves past Since at the next stamp anyway
                if (CacheUse.UsedThisRun(blob.Name))
                    continue;
                var verdict = Look(System.IO.Path.Combine(Path, blob.Name), format.Current);
                looked++;
                if (verdict == true)
                    ledger.Add(blob.Name);
                else if (verdict == false && TryDelete(blob))
                {
                    dropped++;
                    bytes += blob.Size;
                }
                if (looked % 512 == 0)
                    ledger.SaveIfChanged();
                await pace.ReadAsync(System.Math.Min(blob.Size, SealedFile.SealedChunkSize + SealedFile.KeyedHeaderLength)).ConfigureAwait(false);
            }
        }
        finally
        {
            // a trim stopped by shutdown keeps what it already read
            ledger.SaveIfChanged();
        }
        return (looked, dropped, bytes);
    }

    // null = can't tell now (open elsewhere, no key yet), left for a later trim
    private static bool? Look(string path, FormatCheck current)
    {
        try
        {
            Span<byte> head = stackalloc byte[HeadBytes];
            int got = SealedFile.ReadStart(path, head, out long length);
            return current(head[..got], length);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception ex) when (ex is CryptographicException or InvalidDataException or EndOfStreamException)
        {
            // cut short, tampered or sealed under a key this machine no longer has, unreadable for good
            return false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return null;
        }
    }
}
