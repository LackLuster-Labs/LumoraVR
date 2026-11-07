// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Nexus.Diagnostics;
using Lumora.Nexus.Storage;

namespace Lumora.Nexus.Cloud.Cdn;

public sealed class ContentCache : IDisposable
{
    private const string PartialFolder = ".partial";
    private const string PartialExtension = ".part";
    private const string LegacyPartialMarker = ".tmp.";
    private const int CopyChunk = 81920;

    // a partial file this old belongs to no running download, here or in another instance
    private static readonly TimeSpan StalePartial = TimeSpan.FromHours(1);

    private static readonly TimeSpan StampEvery = TimeSpan.FromHours(1);

    private static readonly HttpClient SharedHttp = CreateHttp();

    private readonly LumoraClient _client;
    private readonly string _storagePath;
    private readonly string _partialPath;
    private readonly object _gate = new();
    private readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Task<string?>> _pending = new(StringComparer.Ordinal);
    // one schedule per key, wait doubles up to LongestWait
    // only reads query. ForgetMissing (reload) queries at once and keeps the count -xlinka
    private readonly Dictionary<string, Miss> _missing = new(StringComparer.Ordinal);
    private static readonly TimeSpan FirstWait = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan LongestWait = TimeSpan.FromMinutes(2);

    private struct Miss
    {
        public int Answers;
        public long Due;
    }

    private bool MissingNow(string key)
        => _missing.TryGetValue(key, out var miss) && System.Diagnostics.Stopwatch.GetTimestamp() < miss.Due;

    public static TimeSpan WaitAfter(int answers)
    {
        double seconds = FirstWait.TotalSeconds * System.Math.Pow(2, System.Math.Clamp(answers - 1, 0, 16));
        return TimeSpan.FromSeconds(System.Math.Min(seconds, LongestWait.TotalSeconds));
    }

    private int NoteMissingLocked(string key)
    {
        _missing.TryGetValue(key, out var miss);
        miss.Answers++;
        miss.Due = System.Diagnostics.Stopwatch.GetTimestamp()
            + (long)(WaitAfter(miss.Answers).TotalSeconds * System.Diagnostics.Stopwatch.Frequency);
        _missing[key] = miss;
        return miss.Answers;
    }
    private readonly SemaphoreSlim _trimTurn = new(1, 1);
    private readonly CancellationTokenSource _closing = new();

    private long _usedBytes;
    private long _capacityBytes = 10L * 1024 * 1024 * 1024;

    public string StoragePath => _storagePath;
    public long UsedBytes => Interlocked.Read(ref _usedBytes);
    public long CapacityBytes
    {
        get => Interlocked.Read(ref _capacityBytes);
        set
        {
            Interlocked.Exchange(ref _capacityBytes, Math.Max(0, value));
            if (UsedBytes > CapacityBytes)
                _ = Evict();
        }
    }
    public int EntryCount
    {
        get
        {
            lock (_gate)
                return _entries.Count;
        }
    }
    public double UsageRatio => CapacityBytes > 0 ? (double)UsedBytes / CapacityBytes : 0;

    // safe however full the cache is, a load gets a path and opens it a moment later
    public TimeSpan MinResidency { get; set; } = TimeSpan.FromSeconds(30);

    // tries per download and the wait before the second, each later wait is 3x the previous
    public int DownloadAttempts { get; set; } = 3;
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromMilliseconds(500);

    // no body bytes for this long = dead connection, not a slow one
    public TimeSpan StallTimeout { get; set; } = TimeSpan.FromSeconds(30);

    public event Action<string, TransferProgress>? TransferUpdated;
    public event Action<string>? ContentReady;
    public event Action<string>? ContentRemoved;

    public readonly record struct CachedFile(string Key, long Size, DateTime LastUsedUtc, bool Evictable);

    private readonly bool _seal;

    public ContentCache(LumoraClient client, string storagePath)
    {
        _client = client;
        _storagePath = storagePath;
        _partialPath = Path.Combine(storagePath, PartialFolder);
        _seal = SealedKeys.Available;
        Directory.CreateDirectory(_storagePath);
        IndexExisting();
        _offlineSince = Connectivity.IsOnline ? 0 : 1;
        _onConnectivity = online => Interlocked.Exchange(ref _offlineSince, online ? 0 : DateTime.UtcNow.Ticks);
        Connectivity.StatusChanged += _onConnectivity;
    }

    public void Dispose()
    {
        Connectivity.StatusChanged -= _onConnectivity;
        _closing.Cancel();
    }

    // when the client last went offline, 0 while online, 1 if it already was when the cache opened. a download that
    // meets a fresh outage waits it out
    private long _offlineSince;
    private readonly Action<bool> _onConnectivity;

    // the client reads offline the moment its third failure lands, a beat before StatusChanged fires, that beat
    // counts as fresh
    private bool FreshOutage
    {
        get
        {
            long since = Interlocked.Read(ref _offlineSince);
            return since == 0 || (since > 1 && DateTime.UtcNow.Ticks - since < (2 * Connectivity.CheckInterval).Ticks);
        }
    }

    // from the cached file, downloaded first if missing. the array is the caller's, nothing here keeps it. null when
    // it can't be had
    public Task<byte[]?> Get(Uri uri, CancellationToken ct = default)
    {
        if (uri.Scheme == Uri.UriSchemeFile)
            return ReadLocal(uri.LocalPath, ct);
        var key = KeyOf(uri, out var external);
        return key == null ? Task.FromResult<byte[]?>(null) : Quiet(Read(key, external, ct));
    }

    public Task<byte[]?> Get(string hash, CancellationToken ct = default)
        => IsSha256(hash) ? Quiet(Read(hash.ToLowerInvariant(), null, ct)) : Task.FromResult<byte[]?>(null);

    // cached file path, downloaded first if missing, for readers that want a file not an array. open it soon, past
    // MinResidency an unopened file can be trimmed
    public Task<string?> GetFile(Uri uri, CancellationToken ct = default)
    {
        if (uri.Scheme == Uri.UriSchemeFile)
            return Task.FromResult(File.Exists(uri.LocalPath) ? uri.LocalPath : null);
        var key = KeyOf(uri, out var external);
        return key == null ? Task.FromResult<string?>(null) : Quiet(Locate(key, external, ct));
    }

    public Task<string?> GetFile(string hash, CancellationToken ct = default)
        => IsSha256(hash) ? Quiet(Locate(hash.ToLowerInvariant(), null, ct)) : Task.FromResult<string?>(null);

    public Task Prefetch(string hash, CancellationToken ct = default) => GetFile(hash, ct);
    public Task Prefetch(Uri uri, CancellationToken ct = default) => GetFile(uri, ct);

    // cached bytes only, never downloads. null if missing or the hash doesnt match, a bad file gets deleted
    // for re-uploading a blob the service lost
    public Task<byte[]?> GetCached(string hash, CancellationToken ct = default)
        => IsSha256(hash) ? Quiet(ReadCached(hash.ToLowerInvariant(), ct)) : Task.FromResult<byte[]?>(null);

    // cached file length, -1 if not cached
    public long LengthOf(string hash)
    {
        var key = hash.ToLowerInvariant();
        if (!IsSha256(key))
            return -1;
        lock (_gate)
        {
            if (_entries.TryGetValue(key, out var entry))
                return entry.PlainSize;
        }
        var info = new FileInfo(ResolvePath(key));
        if (info.Exists)
            return _seal ? SealedFile.PlainLength(info.Length, SealedFile.KeyedHeaderLength) : info.Length;
        info = new FileInfo(LegacyPath(key));
        return info.Exists ? info.Length : -1;
    }

    public bool Contains(string hash)
    {
        var key = hash.ToLowerInvariant();
        if (!IsSha256(key))
            return false;
        lock (_gate)
        {
            if (_entries.ContainsKey(key))
                return true;
        }
        return File.Exists(ResolvePath(key)) || File.Exists(LegacyPath(key));
    }

    // deletes the file and its row. an open file keeps both until a later trim
    public void Remove(string hash)
    {
        var key = hash.ToLowerInvariant();
        if (!IsSha256(key))
            return;
        bool removed;
        lock (_gate)
        {
            var path = _entries.TryGetValue(key, out var entry) ? entry.Location : ResolvePath(key);
            removed = DeleteLocked(key, path);
        }
        if (removed)
            ContentRemoved?.Invoke(key);
    }

    // drops the cached copy of a plain web link so the next read refetches it, link targets can change
    // lumora addresses and content service links are hash named and stay. true if a file was removed
    public bool ForgetLink(Uri uri)
    {
        var key = KeyOf(uri, out var external);
        if (key == null || external == null)
            return false;
        bool had;
        lock (_gate)
        {
            had = _entries.ContainsKey(key);
            _missing.Remove(key);
        }
        Remove(key);
        return had;
    }

    public bool IsMissing(Uri uri)
    {
        var key = uri.Scheme == Uri.UriSchemeFile ? null : KeyOf(uri, out _);
        if (key == null)
            return false;
        lock (_gate)
            return MissingNow(key);
    }

    public bool IsMissing(string hash)
    {
        if (!IsSha256(hash))
            return false;
        lock (_gate)
            return MissingNow(hash.ToLowerInvariant());
    }

    // the count stays, so a manual retry doesn't restart a gone part's schedule
    public void ForgetMissing(Uri uri)
    {
        var key = uri.Scheme == Uri.UriSchemeFile ? null : KeyOf(uri, out _);
        if (key != null)
            AskNow(key);
    }

    public void ForgetMissing(string hash)
    {
        if (IsSha256(hash))
            AskNow(hash.ToLowerInvariant());
    }

    private void AskNow(string key)
    {
        lock (_gate)
        {
            if (_missing.TryGetValue(key, out var miss))
                _missing[key] = miss with { Due = 0 };
        }
    }

    public int NoteMissing(string hash)
    {
        if (!IsSha256(hash))
            return 0;
        lock (_gate)
            return NoteMissingLocked(hash.ToLowerInvariant());
    }

    // content hash of a cloud blob address (lumora address or content service link), null otherwise
    public static string? ContentHashOf(Uri? uri)
    {
        if (uri == null || uri.Scheme == Uri.UriSchemeFile)
            return null;
        var key = KeyOf(uri, out var external);
        return external == null ? key : null;
    }

    public void Clear()
    {
        List<string> keys;
        lock (_gate)
            keys = new List<string>(_entries.Keys);
        foreach (var key in keys)
            Remove(key);
    }

    public Task Evict()
    {
        long cutoff = (DateTime.UtcNow - MinResidency).Ticks;
        return Task.Run(() => TrimAsync(cutoff));
    }

    // every file with size and age, for a trim across this cache and other stores
    public IReadOnlyList<CachedFile> Snapshot()
    {
        long cutoff = (DateTime.UtcNow - MinResidency).Ticks;
        lock (_gate)
        {
            var files = new List<CachedFile>(_entries.Count);
            foreach (var entry in _entries.Values)
            {
                files.Add(new CachedFile(entry.Key, entry.Size, new DateTime(entry.LastUsedTicks, DateTimeKind.Utc),
                    entry.Readers == 0 && entry.LastUsedTicks < cutoff));
            }
            return files;
        }
    }

    // skips a file in use, true once it's deleted
    public bool TryEvict(string key) => TryDrop(key.ToLowerInvariant(), (DateTime.UtcNow - MinResidency).Ticks);

    private async Task TrimAsync(long cutoffTicks)
    {
        if (UsedBytes <= CapacityBytes)
            return;
        await _trimTurn.WaitAsync().ConfigureAwait(false);
        try
        {
            long capacity = CapacityBytes;
            if (UsedBytes <= capacity)
                return;
            var oldest = new List<(string Key, long Used)>();
            lock (_gate)
            {
                foreach (var entry in _entries.Values)
                {
                    if (entry.Readers == 0 && entry.LastUsedTicks < cutoffTicks)
                        oldest.Add((entry.Key, entry.LastUsedTicks));
                }
            }
            oldest.Sort((a, b) => a.Used.CompareTo(b.Used));
            foreach (var (key, _) in oldest)
            {
                if (UsedBytes <= capacity)
                    break;
                TryDrop(key, cutoffTicks);
            }
        }
        finally
        {
            _trimTurn.Release();
        }
    }

    private bool TryDrop(string key, long cutoffTicks)
    {
        lock (_gate)
        {
            if (!_entries.TryGetValue(key, out var entry) || entry.Readers > 0 || entry.LastUsedTicks >= cutoffTicks)
                return false;
            if (!DeleteLocked(key, entry.Location))
                return false;
        }
        ContentRemoved?.Invoke(key);
        return true;
    }

    // call under _gate so no download moves a file into the same path meanwhile
    private bool DeleteLocked(string key, string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (DirectoryNotFoundException)
        {
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
        if (_entries.Remove(key, out var entry))
            Interlocked.Add(ref _usedBytes, -entry.Size);
        return true;
    }

    private async Task<byte[]?> Read(string key, Uri? external, CancellationToken ct)
    {
        for (int round = 0; round < 3; round++)
        {
            var entry = Acquire(key);
            if (entry == null)
            {
                if (await Download(key, external, ct).ConfigureAwait(false) == null)
                    return null;
                continue;
            }

            byte[]? bytes = null;
            bool damaged = false;
            try
            {
                bytes = await SealedFile.ReadAnyAsync(entry.Location, null, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
            }
            catch (Exception ex) when (ex is CryptographicException or InvalidDataException or EndOfStreamException)
            {
                damaged = true;
            }
            finally
            {
                Release(entry);
            }
            if (damaged)
            {
                Discard(entry);
                continue;
            }
            if (bytes == null)
            {
                Forget(entry);
                continue;
            }

            // file is named by its hash, a mismatch means damaged or tampered so refetch it
            // checked once per run per file
            if (external == null && !entry.Verified)
            {
                if (!Matches(SHA256.HashData(bytes), key))
                {
                    Discard(entry);
                    continue;
                }
                entry.Verified = true;
            }
            return bytes;
        }
        return null;
    }

    private async Task<byte[]?> ReadCached(string key, CancellationToken ct)
    {
        var entry = Acquire(key);
        if (entry == null)
            return null;
        byte[]? bytes = null;
        bool damaged = false;
        try
        {
            bytes = await SealedFile.ReadAnyAsync(entry.Location, null, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
        }
        catch (Exception ex) when (ex is CryptographicException or InvalidDataException or EndOfStreamException)
        {
            damaged = true;
        }
        finally
        {
            Release(entry);
        }
        if (damaged)
        {
            Discard(entry);
            return null;
        }
        if (bytes == null)
        {
            Forget(entry);
            return null;
        }
        if (!entry.Verified)
        {
            if (!Matches(SHA256.HashData(bytes), key))
            {
                Discard(entry);
                return null;
            }
            entry.Verified = true;
        }
        return bytes;
    }

    private async Task<string?> Locate(string key, Uri? external, CancellationToken ct)
    {
        for (int round = 0; round < 3; round++)
        {
            var entry = Acquire(key);
            if (entry == null)
            {
                if (await Download(key, external, ct).ConfigureAwait(false) == null)
                    return null;
                continue;
            }

            bool sound = false, damaged = false;
            try
            {
                if (external == null && !entry.Verified)
                {
                    sound = await FileMatches(entry.Location, key, ct).ConfigureAwait(false);
                    damaged = !sound;
                    entry.Verified = sound;
                }
                else
                {
                    sound = File.Exists(entry.Location);
                }
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
            }
            catch (Exception ex) when (ex is CryptographicException or InvalidDataException or EndOfStreamException)
            {
                damaged = true;
            }
            finally
            {
                Release(entry);
            }
            if (sound)
                return entry.Location;
            if (damaged)
                Discard(entry);
            else
                Forget(entry);
        }
        return null;
    }

    // row for a key with a reader counted on it. falls back to disk when the index has none since another instance
    // wrote it
    // null if theres no file
    private Entry? Acquire(string key)
    {
        Entry? entry;
        bool stamp = false;
        long now = DateTime.UtcNow.Ticks;
        lock (_gate)
        {
            if (!_entries.TryGetValue(key, out entry))
            {
                var info = new FileInfo(ResolvePath(key));
                bool sealedFile = _seal;
                if (!info.Exists)
                {
                    info = new FileInfo(LegacyPath(key));
                    sealedFile = false;
                }
                if (!info.Exists)
                    return null;
                entry = new Entry(key, info.FullName, info.Length, info.LastWriteTimeUtc.Ticks) { Sealed = sealedFile };
                _entries[key] = entry;
                Interlocked.Add(ref _usedBytes, entry.Size);
            }
            entry.Readers++;
            entry.LastUsedTicks = now;
            if (now - entry.StampTicks > StampEvery.Ticks)
            {
                entry.StampTicks = now;
                stamp = true;
            }
        }
        if (stamp)
        {
            try
            {
                File.SetLastWriteTimeUtc(entry.Location, new DateTime(now, DateTimeKind.Utc));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
        return entry;
    }

    private void Release(Entry entry)
    {
        lock (_gate)
            entry.Readers--;
    }

    // file vanished under us, drop the row, nothing to delete
    private void Forget(Entry entry)
    {
        lock (_gate)
        {
            if (_entries.TryGetValue(entry.Key, out var current) && current == entry && _entries.Remove(entry.Key))
                Interlocked.Add(ref _usedBytes, -entry.Size);
        }
    }

    private void Discard(Entry entry)
    {
        lock (_gate)
        {
            if (_entries.TryGetValue(entry.Key, out var current) && current == entry && _entries.Remove(entry.Key))
                Interlocked.Add(ref _usedBytes, -entry.Size);
            try
            {
                File.Delete(entry.Location);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
        }
        NexusLog.Warn($"ContentCache: {entry.Key} on disk does not hash to its name; fetching it again");
        ContentRemoved?.Invoke(entry.Key);
    }

    // one download per key. a cancelled caller only stops waiting, the download runs until the cache closes
    private Task<string?> Download(string key, Uri? external, CancellationToken ct)
    {
        Task<string?>? task;
        lock (_gate)
        {
            if (MissingNow(key))
                return Task.FromResult<string?>(null);
            if (!_pending.TryGetValue(key, out task))
            {
                // asked while online, read here not when the task gets a thread, the first failures of a burst can flip the
                // client offline before the rest of it even starts
                bool askedOnline = Connectivity.IsOnline;
                var started = Task.Run(() => DownloadWithRetries(key, external, askedOnline));
                _pending[key] = task = started;
                _ = started.ContinueWith(_ =>
                {
                    lock (_gate)
                    {
                        if (_pending.TryGetValue(key, out var kept) && kept == started)
                            _pending.Remove(key);
                    }
                }, TaskScheduler.Default);
            }
        }
        return task.WaitAsync(ct);
    }

    private async Task<string?> DownloadWithRetries(string key, Uri? external, bool askedOnline)
    {
        var ct = _closing.Token;
        var delay = RetryDelay;
        // whoever asked first, flowed in through the Task.Run in Download
        var ask = ContentAsk.Current;
        // asked online or early in an outage then wait up to outageEnds, dont burn the bloody retries on offline rejections - xlinka
        // later requests dont wait the outage out, actual failures still spend retries - xlinka
        bool waitsOut = askedOnline || FreshOutage;
        var outageEnds = DateTime.UtcNow + 2 * (Connectivity.BackoffDuration + Connectivity.CheckInterval);
        int missedBefore;
        lock (_gate)
            missedBefore = _missing.TryGetValue(key, out var before) ? before.Answers : 0;
        for (int attempt = 1; ; attempt++)
        {
            string? path;
            bool transient, missing, turnedAway = false;
            try
            {
                if (waitsOut && !Connectivity.IsOnline)
                    await UntilOnline(outageEnds, ct).ConfigureAwait(false);
                // a world opening with hundreds of pictures queues here instead of opening hundreds of connections at
                // the service in the same instant, see ContentTurns
                using (await ContentTurns.For(external ?? LumoraClient.ContentHost).WaitAsync(ask, ct).ConfigureAwait(false))
                {
                    turnedAway = !Connectivity.IsOnline;
                    (path, transient, missing) = await DownloadOnce(key, external, ct).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                return null;
            }
            catch (Exception ex)
            {
                NexusLog.Error($"ContentCache: download of {external?.ToString() ?? key} failed: {ex.Message}");
                return null;
            }
            if (path != null)
            {
                if (missedBefore > 0)
                    NexusLog.Debug($"ContentCache: {external?.ToString() ?? key} is on the service now, after {missedBefore} answer(s) that it was not");
                return path;
            }
            if (missing)
            {
                int answers;
                lock (_gate)
                    answers = NoteMissingLocked(key);
                if (answers == 1)
                    NexusLog.Debug($"ContentCache: {external?.ToString() ?? key} is not on the service; next ask in {WaitAfter(1).TotalSeconds:0} s, then less often");
                else
                    NexusLog.Debug($"ContentCache: {external?.ToString() ?? key} still not on the service ({answers} answers); next ask in {WaitAfter(answers).TotalSeconds:0} s");
                return null;
            }
            // turned away, or the try that tipped the client offline. either way the next one waits for it to come back
            if (transient && waitsOut && !Connectivity.IsOnline && DateTime.UtcNow < outageEnds && !ct.IsCancellationRequested)
            {
                attempt--;
                continue;
            }
            if (turnedAway && !waitsOut)
                transient = false;
            if (!transient || attempt >= DownloadAttempts || ct.IsCancellationRequested)
            {
                NexusLog.Warn($"ContentCache: could not download {external?.ToString() ?? key} after {attempt} attempt(s)");
                return null;
            }
            try
            {
                await Task.Delay(delay, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return null;
            }
            delay *= 3;
        }
    }

    // the client comes back by itself once its backoff runs out or the health check answers
    private static async Task UntilOnline(DateTime giveUp, CancellationToken ct)
    {
        while (!Connectivity.IsOnline && DateTime.UtcNow < giveUp)
            await Task.Delay(250, ct).ConfigureAwait(false);
    }

    private async Task<(string? Path, bool Transient, bool Missing)> DownloadOnce(string key, Uri? external, CancellationToken ct)
    {
        string? partial = null;
        try
        {
            Directory.CreateDirectory(_partialPath);
            partial = Path.Combine(_partialPath, Guid.NewGuid().ToString("N") + PartialExtension);
            long length;
            byte[]? digest = null;
            await using (var disk = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, CopyChunk, FileOptions.Asynchronous))
            {
                var sealing = _seal ? new SealedWriteStream(disk, null, leaveOpen: true) : null;
                Stream file = sealing != null ? sealing : disk;
                if (external == null)
                {
                    using var sha = SHA256.Create();
                    await using (var hashing = new CryptoStream(file, sha, CryptoStreamMode.Write, leaveOpen: true))
                    {
                        var fetched = await _client.FetchContentHeld(key, hashing, new Relay(this, key), ct).ConfigureAwait(false);
                        if (fetched.Failed)
                            return (null, Transient(fetched.Status), NotThere(fetched.Status));
                        length = fetched.Data;
                        await hashing.FlushFinalBlockAsync(ct).ConfigureAwait(false);
                    }
                    digest = sha.Hash;
                }
                else
                {
                    var (copied, transient, missing) = await CopyFromUrl(key, external, file, ct).ConfigureAwait(false);
                    if (copied < 0)
                        return (null, transient, missing);
                    length = copied;
                }
                if (sealing != null)
                {
                    await sealing.CompleteAsync(ct).ConfigureAwait(false);
                    await sealing.DisposeAsync().ConfigureAwait(false);
                }
                await disk.FlushAsync(ct).ConfigureAwait(false);
                length = disk.Length;
            }

            if (digest != null && !Matches(digest, key))
            {
                NexusLog.Warn($"ContentCache: {key} came down as bytes that do not hash to it; not kept");
                return (null, true, false);
            }

            var final = ResolvePath(key);
            long landed = Land(key, partial, final, length, verified: digest != null, sealedFile: _seal);
            partial = null;
            ContentReady?.Invoke(key);
            await TrimAsync(Math.Min((DateTime.UtcNow - MinResidency).Ticks, landed)).ConfigureAwait(false);
            return (final, false, false);
        }
        catch (OperationCanceledException)
        {
            return (null, !ct.IsCancellationRequested, false);
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException or UnauthorizedAccessException)
        {
            return (null, true, false);
        }
        finally
        {
            if (partial != null)
            {
                try
                {
                    File.Delete(partial);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
    }

    // moves a checked download into place and adds its row in one step under _gate, so a trim never sees one without
    // the other
    // returns when it was filed
    private long Land(string key, string partial, string final, long length, bool verified, bool sealedFile)
    {
        lock (_gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(final)!);
            try
            {
                File.Move(partial, final, overwrite: true);
            }
            catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && File.Exists(final))
            {
                // file already there and open somewhere, that copy wins and gets checked on first read
                try
                {
                    File.Delete(partial);
                }
                catch (Exception inner) when (inner is IOException or UnauthorizedAccessException)
                {
                }
                length = new FileInfo(final).Length;
                verified = false;
            }

            _missing.Remove(key);
            long now = DateTime.UtcNow.Ticks;
            if (_entries.TryGetValue(key, out var entry))
            {
                // pre-sealing file, the sealed one replaces it
                if (!string.Equals(entry.Location, final, StringComparison.OrdinalIgnoreCase) && entry.Readers == 0)
                {
                    try { File.Delete(entry.Location); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                }
                Interlocked.Add(ref _usedBytes, length - entry.Size);
                entry.Location = final;
                entry.Sealed = sealedFile;
                entry.Size = length;
                entry.Verified = verified;
                entry.LastUsedTicks = now;
                entry.StampTicks = now;
            }
            else
            {
                _entries[key] = new Entry(key, final, length, now) { Verified = verified, StampTicks = now, Sealed = sealedFile };
                Interlocked.Add(ref _usedBytes, length);
            }
            return now;
        }
    }

    // streams an outside link into the file. returns the length, or -1 plus whether a retry could help
    private async Task<(long Length, bool Transient, bool Missing)> CopyFromUrl(string key, Uri url, Stream file, CancellationToken ct)
    {
        // not going through LumoraClient so register it here, or link downloads never show on the Debug screen or the
        // world load readout
        TransferRegistry.BeginDownload(key);
        bool ok = false;
        try
        {
            using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
            stall.CancelAfter(StallTimeout);
            using var response = await SharedHttp.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, stall.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                if (Transient(response.StatusCode))
                    ContentTurns.For(url).Strained();
                return (-1, Transient(response.StatusCode), NotThere(response.StatusCode));
            }

            long? declared = response.Content.Headers.ContentLength;
            var state = new TransferProgress { Hash = key, TotalBytes = declared ?? 0, State = TransferState.Active };
            await using var body = await response.Content.ReadAsStreamAsync(stall.Token).ConfigureAwait(false);
            var chunk = ArrayPool<byte>.Shared.Rent(CopyChunk);
            try
            {
                long received = 0;
                while (true)
                {
                    stall.CancelAfter(StallTimeout);
                    int read = await body.ReadAsync(chunk.AsMemory(0, CopyChunk), stall.Token).ConfigureAwait(false);
                    if (read == 0)
                        break;
                    await file.WriteAsync(chunk.AsMemory(0, read), ct).ConfigureAwait(false);
                    received += read;
                    if (declared is long most && received > most)
                        return (-1, true, false);
                    Report(key, state with { TransferredBytes = received });
                }
                // body shorter than the declared length is a broken transfer, not a smaller file
                if (declared is long expected && received != expected)
                    return (-1, true, false);
                ok = true;
                ContentTurns.For(url).Eased();
                return (received, false, false);
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(chunk);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return (-1, true, false);
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException)
        {
            ContentTurns.For(url).Strained();
            throw;
        }
        finally
        {
            TransferRegistry.EndDownload(key, ok);
        }
    }

    private void Report(string key, TransferProgress state)
    {
        TransferRegistry.Report(state, upload: false);
        TransferUpdated?.Invoke(key, state);
    }

    private void RaiseTransfer(string key, TransferProgress state) => TransferUpdated?.Invoke(key, state);

    private string ResolvePath(string key)
    {
        if (!_seal)
            return LegacyPath(key);
        var name = SealedKeys.HideHash(key)!;
        return Path.Combine(_storagePath, name[..2], name);
    }

    private string LegacyPath(string key) => Path.Combine(_storagePath, key[..2], key);

    private static async Task<byte[]?> ReadLocal(string path, CancellationToken ct)
    {
        if (!File.Exists(path))
            return null;
        return await SealedFile.ReadAnyAsync(path, null, ct).ConfigureAwait(false);
    }

    private void IndexExisting()
    {
        long staleBefore = (DateTime.UtcNow - StalePartial).Ticks;
        try
        {
            foreach (var folder in new DirectoryInfo(_storagePath).EnumerateDirectories())
            {
                bool partials = folder.Name == PartialFolder;
                foreach (var file in folder.EnumerateFiles())
                {
                    if (partials || file.Name.Contains(LegacyPartialMarker, StringComparison.Ordinal))
                    {
                        if (file.LastWriteTimeUtc.Ticks < staleBefore)
                        {
                            try
                            {
                                file.Delete();
                            }
                            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                            {
                            }
                        }
                        continue;
                    }
                    var key = file.Name.ToLowerInvariant();
                    bool sealedFile = false;
                    if (!IsSha256(key))
                    {
                        key = _seal ? SealedKeys.RevealHash(file.Name)! : null!;
                        if (key == null)
                            continue;
                        sealedFile = true;
                    }
                    if (_entries.TryGetValue(key, out var had))
                    {
                        // pre-sealing file and its sealed copy both present, only the sealed one counts
                        if (!sealedFile || had.Sealed)
                            continue;
                        _usedBytes -= had.Size;
                    }
                    long used = file.LastWriteTimeUtc.Ticks;
                    _entries[key] = new Entry(key, file.FullName, file.Length, used) { StampTicks = used, Sealed = sealedFile };
                    _usedBytes += file.Length;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            NexusLog.Warn($"ContentCache: could not index '{_storagePath}': {ex.Message}");
        }
    }

    // lumora addresses and content service links key by the blob hash and get verified as that blob
    // any other link keys by the hash of the link itself
    private static string? KeyOf(Uri uri, out Uri? external)
    {
        external = null;
        if (uri.Scheme == ContentHash.Scheme)
        {
            var hash = ContentHash.ParseHash(uri);
            return IsSha256(hash) ? hash.ToLowerInvariant() : null;
        }
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            return null;
        if (ServiceHash(uri) is { } blob)
            return blob;
        external = uri;
        return ContentHash.FromString(uri.ToString());
    }

    private static string? ServiceHash(Uri uri)
    {
        var text = uri.GetLeftPart(UriPartial.Path);
        var config = ServiceConfig.Current;
        foreach (var root in new[] { config.CdnBase, config.ContentBase })
        {
            var prefix = root.TrimEnd('/') + "/content/";
            if (!text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                continue;
            var name = text.Substring(prefix.Length);
            int dot = name.IndexOf('.');
            if (dot >= 0)
                name = name[..dot];
            return IsSha256(name) ? name.ToLowerInvariant() : null;
        }
        return null;
    }

    private static bool IsSha256(string? text)
    {
        if (text == null || text.Length != 64)
            return false;
        foreach (char c in text)
        {
            if (!char.IsAsciiHexDigit(c))
                return false;
        }
        return true;
    }

    private static bool Matches(byte[] digest, string key)
        => string.Equals(Convert.ToHexString(digest), key, StringComparison.OrdinalIgnoreCase);

    private static async Task<bool> FileMatches(string path, string key, CancellationToken ct)
    {
        await using var stream = SealedFile.OpenAny(path);
        return Matches(await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false), key);
    }

    // SEALING OLDER FILES
    public async Task<(int Files, long Bytes)> SealOlderFilesAsync(Func<long, Task> pace, CancellationToken ct)
    {
        if (!_seal)
            return (0, 0);
        int count = 0;
        long bytes = 0;
        var skipped = new HashSet<string>(StringComparer.Ordinal);
        while (!ct.IsCancellationRequested && !_closing.IsCancellationRequested)
        {
            Entry? next = null;
            lock (_gate)
            {
                foreach (var entry in _entries.Values)
                {
                    if (!entry.Sealed && entry.Readers == 0 && !skipped.Contains(entry.Key))
                    {
                        next = entry;
                        break;
                    }
                }
            }
            if (next == null)
                break;
            skipped.Add(next.Key);
            string? partial = null;
            try
            {
                string old = next.Location;
                var plain = await File.ReadAllBytesAsync(old, ct).ConfigureAwait(false);
                if (SealedFile.HasMagic(plain))
                    continue;
                Directory.CreateDirectory(_partialPath);
                partial = Path.Combine(_partialPath, Guid.NewGuid().ToString("N") + PartialExtension);
                await SealedFile.WriteAllBytesAsync(partial, plain, null, ct).ConfigureAwait(false);
                long length = new FileInfo(partial).Length;
                bool current;
                lock (_gate)
                    current = _entries.TryGetValue(next.Key, out var now) && now == next && !now.Sealed;
                if (!current)
                    continue;
                Land(next.Key, partial, ResolvePath(next.Key), length, next.Verified, sealedFile: true);
                partial = null;
                if (File.Exists(old))
                {
                    try { File.Delete(old); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                }
                count++;
                bytes += plain.LongLength;
                await pace(plain.LongLength).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }
            finally
            {
                if (partial != null)
                {
                    try { File.Delete(partial); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                }
            }
        }
        return (count, bytes);
    }

    private static bool Transient(HttpStatusCode status)
        => (int)status >= 500 || status == HttpStatusCode.RequestTimeout || status == HttpStatusCode.TooManyRequests;

    private static bool NotThere(HttpStatusCode status) => status is HttpStatusCode.NotFound or HttpStatusCode.Gone;

    private static async Task<T?> Quiet<T>(Task<T?> work) where T : class
    {
        try
        {
            return await work.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            NexusLog.Warn($"ContentCache: read failed: {ex.Message}");
            return null;
        }
    }

    // one shared client for outside links so connections get pooled
    private static HttpClient CreateHttp()
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            ConnectTimeout = TimeSpan.FromSeconds(15),
        };
        return new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
    }

    private sealed class Relay : IProgress<TransferProgress>
    {
        private readonly ContentCache _cache;
        private readonly string _key;

        public Relay(ContentCache cache, string key)
        {
            _cache = cache;
            _key = key;
        }

        public void Report(TransferProgress value) => _cache.RaiseTransfer(_key, value);
    }

    private sealed class Entry
    {
        public readonly string Key;
        public string Location;
        // bytes on disk, what a trim counts. a sealed file's plaintext is slightly smaller
        public long Size;
        public bool Sealed;
        public long LastUsedTicks;
        public long StampTicks;
        public int Readers;
        public bool Verified;

        public Entry(string key, string location, long size, long lastUsedTicks)
        {
            Key = key;
            Location = location;
            Size = size;
            LastUsedTicks = lastUsedTicks;
        }

        public long PlainSize => Sealed ? SealedFile.PlainLength(Size, SealedFile.KeyedHeaderLength) : Size;
    }
}
