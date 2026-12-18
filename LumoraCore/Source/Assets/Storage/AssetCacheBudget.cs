// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Logging;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Assets;

// one size for everything this device keeps of worlds and avatars it has seen: downloads, received files and the
// per-machine caches built from them (compressed textures, LOD chains, built shapes). least recently used goes first
public static class AssetCacheBudget
{
    private static readonly SemaphoreSlim Turn = new(1, 1);
    private static readonly TimeSpan FirstTrim = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan TrimEvery = TimeSpan.FromMinutes(5);
    // format reads per trim, a first run over a huge folder spreads them over several trims
    private static readonly TimeSpan FormatsPerTrim = TimeSpan.FromSeconds(60);
    private static Timer? _timer;
    private static long _applied = -1;
    private static int _queued;
    private static CancellationTokenSource _stop = new();
    private static DateTime _notBefore;

    public static long CapacityBytes => (long)EngineSettings.AssetCacheGigabytes << 30;

    public static void Start()
    {
        Stop();
        _stop = new CancellationTokenSource();
        // startup is busy enough, even a setting change in the first seconds waits for the first trim
        _notBefore = DateTime.UtcNow + FirstTrim;
        Physics.ShapeBuildCache.RegisterFormat();
        Interlocked.Exchange(ref _applied, -1);
        EngineSettings.Changed += OnSettingsChanged;
        OnSettingsChanged();
        _timer = new Timer(_ => _ = TrimNowAsync(), null, FirstTrim, TrimEvery);
    }

    public static void Stop()
    {
        EngineSettings.Changed -= OnSettingsChanged;
        _timer?.Dispose();
        _timer = null;
        _stop.Cancel();
    }

    // fires on every setting change, only a new size matters and a smaller one trims right away
    private static void OnSettingsChanged()
    {
        long capacity = CapacityBytes;
        if (Interlocked.Exchange(ref _applied, capacity) == capacity)
            return;
        var cache = Engine.Current?.ContentCache;
        if (cache != null)
            cache.CapacityBytes = capacity;
        _ = TrimNowAsync();
    }

    // keep this shit off the calling thread, a trim after the size drops can delete thousands of files - xlinka
    // one waits behind a running trim at most, it reads the size when its turn comes
    public static Task<int> TrimNowAsync()
    {
        if (Interlocked.Exchange(ref _queued, 1) == 1)
            return Task.FromResult(0);
        var ct = _stop.Token;
        return Task.Run(async () =>
        {
            try
            {
                var wait = _notBefore - DateTime.UtcNow;
                if (wait > TimeSpan.Zero)
                    await Task.Delay(wait, ct).ConfigureAwait(false);
                await Turn.WaitAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                Interlocked.Exchange(ref _queued, 0);
                return 0;
            }
            Interlocked.Exchange(ref _queued, 0);
            try
            {
                var engine = Engine.Current;
                var db = engine?.LocalDB;
                return await TrimLockedAsync(engine?.ContentCache, db, db != null ? CacheFolder.Of(db) : null, CapacityBytes, ct)
                    .ConfigureAwait(false);
            }
            finally
            {
                Turn.Release();
            }
        });
    }

    public static Task<int> TrimAsync(ContentCache? cache, LocalDB? db, long capacity)
        => TrimAsync(cache, db, db != null ? CacheFolder.Of(db) : null, capacity, CancellationToken.None);

    public static async Task<int> TrimAsync(ContentCache? cache, LocalDB? db, IReadOnlyList<CacheFolder>? folders, long capacity,
        CancellationToken ct)
    {
        await Turn.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            return await TrimLockedAsync(cache, db, folders, capacity, ct).ConfigureAwait(false);
        }
        finally
        {
            Turn.Release();
        }
    }

    private enum Store : byte
    {
        Download,
        Received,
        Folder,
    }

    private readonly record struct Candidate(long Used, long Size, string Key, Store Store, int Folder, int Index);

    private static async Task<int> TrimLockedAsync(ContentCache? cache, LocalDB? db, IReadOnlyList<CacheFolder>? folders, long capacity,
        CancellationToken ct)
    {
        try
        {
            // database has no files until its index is read, skip its side until a later trim
            if (db != null && !db.Ready.IsCompletedSuccessfully)
                db = null;

            var pace = new CachePace(ct);
            await CacheUse.StampAsync(ct).ConfigureAwait(false);

            var files = new List<Candidate>();
            long used = 0, folderBytes = 0;
            if (cache != null)
            {
                foreach (var file in cache.Snapshot())
                {
                    used += file.Size;
                    if (file.Evictable)
                        files.Add(new Candidate(file.LastUsedUtc.Ticks, file.Size, file.Key, Store.Download, -1, -1));
                }
            }
            if (db != null)
            {
                foreach (var file in db.GetReceivedFiles())
                {
                    used += file.Size;
                    if (file.Evictable)
                        files.Add(new Candidate(file.LastUsedUtc.Ticks, file.Size, file.Key, Store.Received, -1, -1));
                }
            }
            var listed = new List<CacheFolder.Blob>[folders?.Count ?? 0];
            for (int f = 0; f < listed.Length; f++)
            {
                var blobs = await folders![f].ListAsync(pace).ConfigureAwait(false);
                listed[f] = blobs;
                for (int i = 0; i < blobs.Count; i++)
                {
                    var blob = blobs[i];
                    used += blob.Size;
                    folderBytes += blob.Size;
                    if (blob.Evictable)
                        files.Add(new Candidate(blob.WrittenTicks, blob.Size, blob.Name, Store.Folder, f, i));
                }
            }

            int dropped = 0;
            bool released = false;
            var gone = new HashSet<(int, int)>();
            if (used > capacity)
            {
                files.Sort((a, b) => a.Used.CompareTo(b.Used));
                foreach (var file in files)
                {
                    if (used <= capacity)
                        break;
                    bool done = file.Store switch
                    {
                        Store.Download => cache!.TryEvict(file.Key),
                        Store.Received => db!.TryReleaseReceived(file.Key),
                        _ => folders![file.Folder].TryDelete(listed[file.Folder][file.Index]),
                    };
                    if (!done)
                        continue;
                    used -= file.Size;
                    dropped++;
                    released |= file.Store == Store.Received;
                    if (file.Store == Store.Folder)
                    {
                        folderBytes -= file.Size;
                        gone.Add((file.Folder, file.Index));
                    }
                    await pace.DeletedAsync(file.Size).ConfigureAwait(false);
                }
            }
            if (released)
                await db!.SaveRecordsAsync().ConfigureAwait(false);

            // files an older build wrote that this one would refuse go whatever the size, read once each and remembered
            int looked = 0, old = 0;
            long until = Stopwatch.GetTimestamp() + (long)(FormatsPerTrim.TotalSeconds * Stopwatch.Frequency);
            for (int f = 0; f < listed.Length; f++)
            {
                var kept = new List<CacheFolder.Blob>(listed[f].Count);
                for (int i = 0; i < listed[f].Count; i++)
                {
                    if (!gone.Contains((f, i)))
                        kept.Add(listed[f][i]);
                }
                var (checkedFiles, oldFiles, oldBytes) = await folders![f].DropOldFormatsAsync(kept, pace, until).ConfigureAwait(false);
                looked += checkedFiles;
                old += oldFiles;
                used -= oldBytes;
                folderBytes -= oldBytes;
            }

            if (dropped > 0 || old > 0)
            {
                Logger.Log($"AssetCacheBudget: let go of {dropped} cached file(s) and {old} in an older format; {used >> 20} MB of "
                    + $"{capacity >> 20} MB in use, {folderBytes >> 20} MB of it built on this machine; "
                    + $"{pace.Deletes + old} deletes and {pace.Reads} reads spread over {pace.Rested.TotalSeconds:0.#} s");
            }
            else if (used > capacity)
            {
                Logger.LogOnce("AssetCacheBudget.held", $"AssetCacheBudget: {used >> 20} MB of {capacity >> 20} MB in use, the rest is "
                    + "in use this run and goes on a later one");
            }
            return dropped + old;
        }
        catch (OperationCanceledException)
        {
            return 0;
        }
        catch (Exception ex)
        {
            Logger.Warn($"AssetCacheBudget: trim failed: {ex.Message}");
            return 0;
        }
    }
}
