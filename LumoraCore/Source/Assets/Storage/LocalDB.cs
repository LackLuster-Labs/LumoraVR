// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Logging;
using Lumora.Core.Persistence;
using Lumora.Core.Phos;
using Lumora.Nexus.Storage;

namespace Lumora.Core.Assets;

public class LocalDB : IDisposable
{
    public enum ImportLocation
    {
        Original,
        Copy,
        Move
    }

    private readonly string _basePath;
    // the blobs and caches, the data folder's own LocalDB unless this machine moved them. the index and machine id
    // always stay in _basePath -xlinka
    private readonly string _cacheRoot;
    private readonly string _machineId;
    private readonly Dictionary<string, LocalAssetRecord> _assetRecords = new();
    // rows by table and id, kept apart from assets so a row never resolves as a file
    private readonly Dictionary<string, LocalAssetRecord> _rows = new();
    private readonly Dictionary<string, LocalAssetRecord> _byPath = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _lock = new();
    private readonly SemaphoreSlim _recordsGate = new(1, 1);
    private long _recordsChanged;
    private long _recordsWritten;
    private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _initialized;
    // false when an index on disk failed to read, then nothing on disk can be judged by the records alone
    private bool _recordsSound = true;

    // received files resolved or written after this are in use this run, never released
    private readonly DateTime _openedUtc = DateTime.UtcNow;

    // CACHE FILES AT REST
    // per-file random key lives only in the record. readers get bytes or a decrypting stream, never a path
    // pre-sealing files still read, the header shows which, and the background pass seals each in place -xlinka

    // PLAIN THEORA
    // godots Theora decoder only opens by path ffs and its the only one on Android, no libVLC, so it stays plain there -xlinka
    public static bool KeepsTheoraPlain => Engine.CurrentPlatform == Platform.Android;

    // Theora id header "\x80theora" sits in a beginning-of-stream page near the front, after the Ogg skeleton page if
    // theres one
    // Ogg Vorbis audio decodes from memory like any sound and doesnt count
    public static bool IsTheoraVideo(ReadOnlySpan<byte> head)
    {
        if (head.Length < 4 || head[0] != 'O' || head[1] != 'g' || head[2] != 'g' || head[3] != 'S')
            return false;
        return head.IndexOf(TheoraMarker) >= 0;
    }

    // 0x80 + "theora". not a u8 literal or 0x80 gets encoded as two fucking UTF-8 bytes
    private static ReadOnlySpan<byte> TheoraMarker => [0x80, (byte)'t', (byte)'h', (byte)'e', (byte)'o', (byte)'r', (byte)'a'];

    private const int TheoraHeadBytes = 4096;

    private static bool StaysPlain(ReadOnlySpan<byte> head) => KeepsTheoraPlain && IsTheoraVideo(head);

    // only these are worth sniffing, a video is filed under its container's format
    private static bool MayBeTheora(string? extension)
        => string.IsNullOrEmpty(extension) || extension.Equals(".ogv", StringComparison.OrdinalIgnoreCase)
           || extension.Equals(".ogg", StringComparison.OrdinalIgnoreCase);

    public string MachineId => _machineId;

    public string BasePath => _basePath;

    public string CacheRoot => _cacheRoot;

    // done once the index is read. engine kicks the read off unawaited so no rows or records before this
    public Task Ready => _ready.Task;

    public LocalDB(string? dbPath = null, string? cacheRoot = null)
    {
        LocalEncryption.WireSealedStorage();
        _basePath = dbPath ?? GetDefaultBasePath();
        _cacheRoot = cacheRoot ?? _basePath;
        _machineId = GetOrCreateMachineId();
    }

    public async Task InitializeAsync()
    {
        if (_initialized) return;

        Directory.CreateDirectory(_basePath);
        Directory.CreateDirectory(GetAssetCachePath());
        Directory.CreateDirectory(GetTempPath());

        await LoadAssetRecordsAsync().ConfigureAwait(false);

        _initialized = true;
        _ready.TrySetResult();
        Logger.Log($"LocalDB: Initialized at '{_basePath}' with machine ID '{_machineId}'"
            + (string.Equals(_cacheRoot, _basePath, StringComparison.Ordinal) ? "" : $", cache in '{_cacheRoot}'"));

        // engine hardly ever reaches Dispose so sweep here. stale only, another instance on this folder might be writing
        _ = Task.Run(() => CleanupTempFiles(TimeSpan.FromHours(1)));
    }

    public async Task<string> ImportLocalAssetAsync(string filePath, ImportLocation location = ImportLocation.Copy)
    {
        if (!File.Exists(filePath))
        {
            Logger.Error($"LocalDB: File not found: {filePath}");
            return null!;
        }

        var hash = await ComputeFileHashAsync(filePath).ConfigureAwait(false);
        var localUri = $"local://{_machineId}/{hash}";

        // a record whose file is gone counts as nothing, the import writes it again
        // a received one becomes this machine's own once imported here
        if (await HeldAsync(hash, promote: true, writeIndex: true).ConfigureAwait(false))
        {
            if (location == ImportLocation.Move)
                TryDelete(filePath);
            Logger.Debug($"LocalDB: Asset already imported: {localUri}");
            return localUri;
        }

        var extension = Path.GetExtension(filePath);
        try
        {
            if (location == ImportLocation.Original)
            {
                // Original references the source in place. that file is the users not the caches so leave it alone
                var original = new LocalAssetRecord
                {
                    Hash = hash,
                    LocalUri = localUri,
                    FilePath = filePath,
                    OriginalPath = filePath,
                    OriginalFileName = Path.GetFileName(filePath),
                    Extension = extension,
                    ImportedAt = DateTime.UtcNow,
                    FileSize = new FileInfo(filePath).Length,
                };
                lock (_lock)
                    PutLocked(original);
                await SaveAssetRecordsAsync().ConfigureAwait(false);
                Logger.Debug($"LocalDB: Imported '{Path.GetFileName(filePath)}' -> {localUri}");
                return localUri;
            }

            bool plain = KeepsTheoraPlain && MayBeTheora(extension)
                && IsTheoraVideo(await ReadHeadAsync(filePath, TheoraHeadBytes).ConfigureAwait(false));
            return await OneWrite(hash, async () =>
            {
                var (path, key, size) = plain
                    ? await CopyPlainAsync(filePath).ConfigureAwait(false)
                    : await SealFileAsync(filePath).ConfigureAwait(false);
                if (location == ImportLocation.Move)
                    TryDelete(filePath);
                var record = new LocalAssetRecord
                {
                    Hash = hash,
                    LocalUri = localUri,
                    FilePath = path,
                    OriginalPath = filePath,
                    OriginalFileName = Path.GetFileName(filePath),
                    Extension = extension,
                    ImportedAt = DateTime.UtcNow,
                    FileSize = size,
                    Encrypted = key != null,
                    EncryptionKey = key,
                };
                string? replaced;
                lock (_lock)
                    replaced = PutLocked(record);
                Retire(replaced);
                await SaveAssetRecordsAsync().ConfigureAwait(false);
                Logger.Debug($"LocalDB: Imported '{Path.GetFileName(filePath)}' -> {localUri}");
                return localUri;
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Logger.Error($"LocalDB: Failed to import '{filePath}': {ex.Message}");
            return null!;
        }
    }

    // received = bytes from elsewhere like a cloud blob, evictable and refetchable
    // writeIndex false = caller writes the index through its own SaveRecordsAsync after its batch -xlinka
    public async Task<string> SaveAssetAsync(byte[] data, string extension = ".lmesh", bool received = false, bool writeIndex = true)
    {
        if (data == null)
        {
            Logger.Error("LocalDB: SaveAssetAsync called with null data");
            return null!;
        }

        if (!string.IsNullOrEmpty(extension) && !extension.StartsWith("."))
            extension = "." + extension;

        var hash = ComputeBytesHash(data);
        var localUri = $"local://{_machineId}/{hash}";

        if (await HeldAsync(hash, promote: !received, writeIndex).ConfigureAwait(false))
        {
            Logger.Debug($"LocalDB: Asset already saved: {localUri}");
            return localUri;
        }

        try
        {
            return await OneWrite(hash, async () =>
            {
                // hash is of the PLAINTEXT so dedup, transfer and cloud see the same address whatever is on disk here -xlinka
                var (path, key) = await StoreBytesAsync(data).ConfigureAwait(false);
                var record = new LocalAssetRecord
                {
                    Hash = hash,
                    LocalUri = localUri,
                    FilePath = path,
                    OriginalPath = localUri,
                    OriginalFileName = hash + extension,
                    Extension = extension,
                    ImportedAt = DateTime.UtcNow,
                    FileSize = data.LongLength,
                    Encrypted = key != null,
                    EncryptionKey = key,
                    Received = received
                };
                string? replaced;
                lock (_lock)
                    replaced = PutLocked(record);
                Retire(replaced);

                if (writeIndex)
                    await IndexAsync(received).ConfigureAwait(false);
                else
                    Interlocked.Increment(ref _recordsChanged);
                Logger.Debug($"LocalDB: Saved {data.Length}-byte asset -> {localUri}");
                return localUri;
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Logger.Error($"LocalDB: Failed to save asset {localUri}: {ex.Message}");
            return null!;
        }
    }

    private async Task<bool> HeldAsync(string key, bool promote, bool writeIndex)
    {
        bool held = false, promoted = false;
        lock (_lock)
        {
            if (_assetRecords.TryGetValue(key, out var existing) && File.Exists(existing.FilePath))
            {
                held = true;
                promoted = promote && Promote(existing);
            }
        }
        if (promoted && writeIndex)
            await SaveAssetRecordsAsync().ConfigureAwait(false);
        return held;
    }

    public Task<string> SaveMeshAsync(PhosMesh mesh)
    {
        if (mesh == null)
            return Task.FromResult<string>(null!);

        // catch synchronous serialization failures so one bad mesh falls back to its source URI - xlinka
        byte[] data;
        try
        {
            data = PhosMeshSerializer.Serialize(mesh);
        }
        // body cap throws InvalidDataException not just NotSupportedException. miss it and one oversized mesh takes
        // the whole fucking import down -xlinka
        catch (Exception ex) when (ex is NotSupportedException or InvalidDataException)
        {
            Logger.Warn($"LocalDB: mesh cannot be baked, falling back to the source model - {ex.Message}");
            return Task.FromResult<string>(null!);
        }

        return SaveAssetAsync(data, ".lmesh");
    }

    // record goes first then the file, so a crash leaves a stray file not a record naming nothing
    // a file outside the cache like an import kept in place never gets deleted here
    public async Task<bool> DeleteAssetAsync(string localUri)
    {
        var key = ExtractKey(localUri);
        if (string.IsNullOrEmpty(key))
            return false;

        LocalAssetRecord? record;
        lock (_lock)
        {
            if (!DropLocked(key!, out record))
                return true;
        }

        if (!await SaveAssetRecordsAsync().ConfigureAwait(false))
            return false;
        if (!string.IsNullOrEmpty(record!.FilePath) && IsInAssetCache(record.FilePath))
        {
            try { File.Delete(record.FilePath); } catch { /* a stray file now, but nothing names it */ }
        }
        return true;
    }

    // only received files are evictable and imports or saves make them local
    // files resolved or written this run stay until a later run - xlinka

    public readonly record struct ReceivedFile(string Key, long Size, DateTime LastUsedUtc, bool Evictable);

    public List<ReceivedFile> GetReceivedFiles()
    {
        var files = new List<ReceivedFile>();
        lock (_lock)
        {
            foreach (var record in _assetRecords.Values)
            {
                if (!record.Received)
                    continue;
                var used = record.LastUsedUtc > record.ImportedAt ? record.LastUsedUtc : record.ImportedAt;
                files.Add(new ReceivedFile(record.Hash, record.FileSize, used, !InUseThisRun(record) && IsInAssetCache(record.FilePath)));
            }
        }
        return files;
    }

    // deletes and forgets a received file unless it's in use this run or open somewhere
    // file goes first, one that won't delete keeps its record. SaveRecordsAsync writes the index after a batch
    public bool TryReleaseReceived(string key)
    {
        lock (_lock)
        {
            if (!_assetRecords.TryGetValue(key, out var record) || !record.Received || InUseThisRun(record)
                || !IsInAssetCache(record.FilePath))
                return false;
            try
            {
                File.Delete(record.FilePath);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return false;
            }
            DropLocked(key, out _);
            return true;
        }
    }

    public bool Keep(string localUri)
    {
        var key = ExtractKey(localUri);
        if (string.IsNullOrEmpty(key))
            return false;
        bool promoted;
        lock (_lock)
            promoted = _assetRecords.TryGetValue(key!, out var record) && Promote(record);
        if (promoted)
            _ = SaveAssetRecordsAsync();
        return promoted;
    }

    public Task<bool> SaveRecordsAsync() => SaveAssetRecordsAsync();

    private static bool Promote(LocalAssetRecord record)
    {
        if (!record.Received)
            return false;
        record.Received = false;
        return true;
    }

    private bool IsReceived(string? localUri)
    {
        var key = string.IsNullOrEmpty(localUri) ? null : ExtractKey(localUri!);
        if (string.IsNullOrEmpty(key))
            return false;
        lock (_lock)
            return _assetRecords.TryGetValue(key!, out var record) && record.Received;
    }

    private bool InUseThisRun(LocalAssetRecord record) => record.LastUsedUtc >= _openedUtc || record.ImportedAt >= _openedUtc;

    private bool IsInAssetCache(string? path)
        => !string.IsNullOrEmpty(path) && path!.StartsWith(GetAssetCachePath(), StringComparison.OrdinalIgnoreCase);

    // DERIVED ASSETS
    // key = base hash plus suffix not content hash, so its addressable before it exists and requestable from the base
    // URI alone
    // URI keeps the owners machine id so the peer transferer serves it. no derived-asset manifest replicates -xlinka

    // '~' is URI-unreserved, filename-safe and never in a hex hash, so it's an unambiguous split point
    private const char DerivedSeparator = '~';

    // base URI with suffix appended to the hash, keeps the base's machine id so the owner still serves it
    // null if the base isn't local:// or is already derived
    public static string? DeriveUri(string? baseLocalUri, string suffix)
    {
        if (string.IsNullOrEmpty(baseLocalUri) || string.IsNullOrEmpty(suffix))
            return null;
        if (!baseLocalUri!.StartsWith("local://", StringComparison.Ordinal))
            return null;
        if (baseLocalUri.IndexOf(DerivedSeparator) >= 0)
            return null;
        return baseLocalUri + DerivedSeparator + suffix;
    }

    public static string? GetBaseUri(string? localUri)
    {
        if (string.IsNullOrEmpty(localUri))
            return localUri;
        int separator = localUri!.IndexOf(DerivedSeparator);
        return separator < 0 ? localUri : localUri.Substring(0, separator);
    }

    public Task<string> SaveDerivedAssetAsync(string baseLocalUri, string suffix, byte[] data, string extension, bool received = false,
        bool writeIndex = true)
    {
        var uri = DeriveUri(baseLocalUri, suffix);
        var key = uri == null ? null : ExtractKey(uri);
        if (uri != null && key != null && FromPeer(uri, key, received))
            key = PeerKey(PlainKey(uri)!, MachineOf(uri));
        if (uri == null || data == null || string.IsNullOrEmpty(key))
        {
            Logger.Error($"LocalDB: cannot derive asset '{suffix}' from '{baseLocalUri}'");
            return Task.FromResult<string>(null!);
        }
        return OneWrite(key!, () => WriteDerivedAssetAsync(baseLocalUri, uri, key!, data, extension, received, writeIndex));
    }

    private async Task<string> WriteDerivedAssetAsync(string baseLocalUri, string uri, string key, byte[] data, string extension,
        bool received, bool writeIndex)
    {
        if (!string.IsNullOrEmpty(extension) && !extension.StartsWith("."))
            extension = "." + extension;

        if (received)
        {
            LocalAssetRecord? had;
            lock (_lock)
                _assetRecords.TryGetValue(key, out had);
            if (had != null && had.FileSize == data.LongLength && File.Exists(had.FilePath))
                return uri;
        }

        (string Path, byte[]? Key) written;
        try
        {
            written = await StoreBytesAsync(data).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Logger.Error($"LocalDB: failed to save derived asset {uri}: {ex.Message}");
            return null!;
        }

        var record = new LocalAssetRecord
        {
            Hash = key,
            LocalUri = uri,
            FilePath = written.Path,
            OriginalPath = baseLocalUri,
            OriginalFileName = key + extension,
            Extension = extension,
            ImportedAt = DateTime.UtcNow,
            FileSize = data.LongLength,
            Encrypted = written.Key != null,
            EncryptionKey = written.Key,
            Received = received || IsReceived(baseLocalUri),
        };

        string? replaced;
        lock (_lock)
            replaced = PutLocked(record);
        Retire(replaced);

        if (writeIndex)
            await IndexAsync(received).ConfigureAwait(false);
        else
            Interlocked.Increment(ref _recordsChanged);
        return uri;
    }

    // a received file can be fetched again so its load doesnt wait for the whole index to hit the disk. on a lived
    // in database thats 100 to 250 ms a sidecar, and every texture of a world opening waits on its sidecar first.
    // the record is in memory already and the write still goes out, coalesced with the rest -xlinka
    private Task IndexAsync(bool received)
    {
        var saving = SaveAssetRecordsAsync();
        return received ? Task.CompletedTask : saving;
    }

    // ADOPTION
    // trust the URI's address and verify on a background thread, rehashing rereads every byte on the decode thread
    // mismatched peer bytes get one load then lose record and file. transfer lands sealed so adopting is a rename
    // synchronous since the caller decodes next and the decoder reads the format from this record -xlinka
    public string? AdoptGatheredAsset(string localUri, string filePath, string? format = null, byte[]? sealedWith = null)
    {
        var key = PlainKey(localUri);
        if (string.IsNullOrEmpty(key) || string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
            return null;
        if (FromPeer(localUri, key!, received: true))
        {
            // one made here already serves every address of it
            lock (_lock)
            {
                if (_assetRecords.TryGetValue(key!, out var own) && !own.Received && File.Exists(own.FilePath))
                {
                    try { File.Delete(filePath); } catch { /* temp sweep gets it */ }
                    return own.FilePath;
                }
            }
            key = PeerKey(key!, MachineOf(localUri));
        }

        lock (_lock)
        {
            if (_assetRecords.TryGetValue(key!, out var existing) && File.Exists(existing.FilePath))
            {
                // idempotent, same file the record already points at so do nothing. deleting it would trash the cache
                // entry being made
                if (string.Equals(existing.FilePath, filePath, StringComparison.OrdinalIgnoreCase))
                    return existing.FilePath;

                try { File.Delete(filePath); } catch { /* temp sweep gets it */ }
                return existing.FilePath;
            }
        }

        if (sealedWith == null && SealedFile.IsSealed(filePath))
        {
            Logger.Error($"LocalDB: {localUri} arrived sealed with no key to open it");
            TryDelete(filePath);
            return null;
        }

        var extension = format;
        if (string.IsNullOrEmpty(extension))
            extension = Path.GetExtension(filePath);
        if (!string.IsNullOrEmpty(extension) && !extension!.StartsWith("."))
            extension = "." + extension;

        if (sealedWith != null && KeepsTheoraPlain && MayBeTheora(extension))
        {
            try
            {
                if (IsTheoraVideo(SealedHead(filePath, sealedWith)))
                {
                    var plainTemp = GetTempFilePath();
                    using (var source = SealedFile.OpenRead(filePath, sealedWith))
                    using (var target = new FileStream(plainTemp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 16))
                        source.CopyTo(target, 1 << 20);
                    TryDelete(filePath);
                    filePath = plainTemp;
                    sealedWith = null;
                }
            }
            catch (Exception ex) when (ex is IOException or CryptographicException or InvalidDataException)
            {
                Logger.Error($"LocalDB: could not open {localUri} as it arrived: {ex.Message}");
                TryDelete(filePath);
                return null;
            }
        }

        var targetPath = NewCachePath();
        long size;
        try
        {
            // rename not copy, temp and cache dirs are on the same volume by construction
            File.Move(filePath, targetPath);
            long onDisk = new FileInfo(targetPath).Length;
            size = sealedWith != null ? SealedFile.PlainLength(onDisk, SealedFile.HeaderLength) : onDisk;
        }
        catch (Exception ex)
        {
            Logger.Error($"LocalDB: failed to adopt gathered asset {localUri}: {ex.Message}");
            return null;
        }

        var record = new LocalAssetRecord
        {
            Hash = key!,
            LocalUri = localUri,
            FilePath = targetPath,
            OriginalPath = localUri,
            OriginalFileName = key + extension,
            Extension = extension,
            ImportedAt = DateTime.UtcNow,
            FileSize = size,
            Encrypted = sealedWith != null,
            EncryptionKey = sealedWith,
            Verified = false,
            Received = true
        };

        string? replaced;
        lock (_lock)
            replaced = PutLocked(record);
        Retire(replaced);

        _ = SaveAssetRecordsAsync();
        VerifyAdoptedInBackground(key!, targetPath, sealedWith);
        if (sealedWith == null)
            CacheSealing.Nudge();

        Logger.Debug($"LocalDB: adopted gathered asset -> {localUri} ({size} bytes, '{extension}')");
        return targetPath;
    }

    // derived keys are base hash + suffix, not a hash of their own bytes, nothing to check. only bare hashes get verified
    private static bool IsContentHashKey(string key)
    {
        if (key.Length != 64)
            return false;
        foreach (var c in key)
        {
            bool hex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f');
            if (!hex)
                return false;
        }
        return true;
    }

    private void VerifyAdoptedInBackground(string key, string path, byte[]? fileKey)
    {
        if (!IsContentHashKey(key))
            return;

        _ = Task.Run(async () =>
        {
            try
            {
                string actual;
                await using (var stream = AssetFiles.Open(path, fileKey))
                    actual = Convert.ToHexString(await SHA256.HashDataAsync(stream).ConfigureAwait(false)).ToLowerInvariant();
                if (actual == key)
                {
                    lock (_lock)
                    {
                        if (_assetRecords.TryGetValue(key, out var record))
                            record.Verified = true;
                    }
                    await SaveAssetRecordsAsync();
                    return;
                }

                Logger.Error($"LocalDB: adopted asset '{key}' hashes to '{actual}'; a peer served content that is not what was asked for. Dropping it.");
                bool dropped;
                lock (_lock)
                {
                    // only drop the entry if it's still the one we adopted, a local import of the same hash may have
                    // replaced it while hashing and that one is fine
                    dropped = _assetRecords.TryGetValue(key, out var record)
                        && string.Equals(record.FilePath, path, StringComparison.OrdinalIgnoreCase)
                        && DropLocked(key, out _);
                }

                if (!dropped)
                    return;

                try { File.Delete(path); } catch { /* record is gone either way */ }
                await SaveAssetRecordsAsync();
            }
            catch (Exception ex)
            {
                Logger.Warn($"LocalDB: could not verify adopted asset '{key}': {ex.Message}");
            }
        });
    }

    // METADATA

    // empty when the asset is unknown here
    public IReadOnlyDictionary<string, string>? GetAssetMetadata(string localUri)
    {
        var key = ExtractKey(localUri);
        if (string.IsNullOrEmpty(key))
            return null;
        lock (_lock)
        {
            return _assetRecords.TryGetValue(key, out var record) ? record.Metadata : null;
        }
    }

    // no-op when the asset isnt in this db, like a peer-owned asset never received
    public async Task SetAssetMetadataAsync(string localUri, Action<IDictionary<string, string>> mutate, bool writeIndex = true)
    {
        var key = ExtractKey(localUri);
        if (string.IsNullOrEmpty(key) || mutate == null)
            return;

        lock (_lock)
        {
            if (!_assetRecords.TryGetValue(key, out var record))
                return;
            // replaced never changed in place, the index writer and GetAssetMetadata callers read snapshots outside
            // the lock
            // grow it under a reader and .NET throws "collection was modified" and bins that index write -xlinka
            var metadata = record.Metadata == null ? new Dictionary<string, string>() : new Dictionary<string, string>(record.Metadata);
            mutate(metadata);
            record.Metadata = metadata;
        }

        if (writeIndex)
            await SaveAssetRecordsAsync().ConfigureAwait(false);
        else
            Interlocked.Increment(ref _recordsChanged);
    }

    // ROWS
    // kept beside asset records, never among them, so no row can resolve as an asset -xlinka

    public List<(string Id, Dictionary<string, string> Fields)> GetRows(string table)
    {
        var rows = new List<(string, Dictionary<string, string>)>();
        lock (_lock)
        {
            foreach (var record in _rows.Values)
            {
                if (record.Table == table)
                    rows.Add((record.Hash, new Dictionary<string, string>(record.Metadata)));
            }
        }
        return rows;
    }

    // true once the index on disk holds the row
    public Task<bool> PutRowAsync(string table, string id, IReadOnlyDictionary<string, string> fields)
    {
        var record = new LocalAssetRecord
        {
            Hash = id,
            Table = table,
            ImportedAt = DateTime.UtcNow,
            Metadata = new Dictionary<string, string>(fields),
        };
        lock (_lock)
        {
            _rows[RowKey(table, id)] = record;
        }
        return SaveAssetRecordsAsync();
    }

    public Task<bool> DeleteRowAsync(string table, string id)
    {
        lock (_lock)
        {
            if (!_rows.Remove(RowKey(table, id)))
                return Task.FromResult(true);
        }
        return SaveAssetRecordsAsync();
    }

    private static string RowKey(string table, string id) => table + "/" + id;

    // peer variants and metadata belong to that machines address
    // verified base hashes and locally built variants can be shared across addresses - xlinka
    private string? ExtractKey(string localUri)
    {
        var key = PlainKey(localUri);
        if (key == null || key.IndexOf(DerivedSeparator) < 0)
            return key;
        lock (_lock)
        {
            if (_assetRecords.ContainsKey(key))
                return key;
            var peer = PeerKey(key, MachineOf(localUri));
            return _assetRecords.ContainsKey(peer) ? peer : key;
        }
    }

    private static string? PlainKey(string localUri)
    {
        if (string.IsNullOrEmpty(localUri) || !localUri.StartsWith("local://", StringComparison.Ordinal))
            return null;
        var parts = localUri.Substring(8).Split('/');
        return parts.Length < 2 ? null : parts[1];
    }

    private const char PeerSeparator = '@';

    private static string MachineOf(string? localUri)
    {
        if (string.IsNullOrEmpty(localUri) || !localUri!.StartsWith("local://", StringComparison.Ordinal))
            return string.Empty;
        int slash = localUri.IndexOf('/', 8);
        return slash > 8 ? localUri.Substring(8, slash - 8) : string.Empty;
    }

    // "?" for an unknown machine matches no address, so the file gets fetched again from whichever peer has it
    private static string PeerKey(string key, string machine) => key + PeerSeparator + (machine.Length > 0 ? machine : "?");

    // a derived file that arrived from a peer for a peer's address
    private bool FromPeer(string localUri, string key, bool received)
        => received && key.IndexOf(DerivedSeparator) >= 0 && !string.Equals(MachineOf(localUri), _machineId, StringComparison.Ordinal);

    // bytes on disk are sealed, read through ReadAssetBytesAsync or OpenRead and never from this path
    public string GetFilePath(string localUri)
    {
        var record = Touch(localUri);
        return record?.FilePath!;
    }

    private LocalAssetRecord? Touch(string localUri)
    {
        var key = ExtractKey(localUri);
        if (string.IsNullOrEmpty(key))
            return null;
        lock (_lock)
        {
            if (!_assetRecords.TryGetValue(key!, out var record))
                return null;
            record.LastUsedUtc = DateTime.UtcNow;
            return record;
        }
    }

    public bool Exists(string localUri)
    {
        var path = GetFilePath(localUri);
        return path != null && File.Exists(path);
    }

    // filed format with its dot, "" when unknown. sealed file names have no extension, only the record holds it
    public string GetExtension(string localUri)
    {
        var key = ExtractKey(localUri);
        if (string.IsNullOrEmpty(key))
            return string.Empty;
        lock (_lock)
            return _assetRecords.TryGetValue(key!, out var record) ? ExtensionOf(record) : string.Empty;
    }

    // source file name of an import, null if this machine didnt import it since peer or cloud copies are filed by hash
    public string? GetImportedName(string localUri)
    {
        var key = ExtractKey(localUri);
        if (string.IsNullOrEmpty(key))
            return null;
        lock (_lock)
        {
            if (!_assetRecords.TryGetValue(key!, out var record) || string.IsNullOrEmpty(record.OriginalPath)
                || record.OriginalPath.StartsWith("local://", StringComparison.Ordinal))
                return null;
            return string.IsNullOrEmpty(record.OriginalFileName) ? null : record.OriginalFileName;
        }
    }

    // pre-sealing file name, so its key or for an import kept in place that files own name
    // the clouds part list for a save records it
    public string? GetStoredName(string localUri)
    {
        var key = ExtractKey(localUri);
        if (string.IsNullOrEmpty(key))
            return null;
        lock (_lock)
        {
            if (!_assetRecords.TryGetValue(key!, out var record))
                return null;
            return IsInAssetCache(record.FilePath) ? record.Hash : Path.GetFileNameWithoutExtension(record.FilePath);
        }
    }

    public static string ExtensionOf(LocalAssetRecord record)
    {
        if (!string.IsNullOrEmpty(record.Extension))
            return record.Extension!;
        var fromPath = string.IsNullOrEmpty(record.FilePath) ? null : Path.GetExtension(record.FilePath);
        if (!string.IsNullOrEmpty(fromPath))
            return fromPath!;
        return string.IsNullOrEmpty(record.OriginalFileName) ? string.Empty : Path.GetExtension(record.OriginalFileName) ?? string.Empty;
    }

    // plaintext length, -1 when not held here
    public long GetPlainSize(string localUri)
    {
        var key = ExtractKey(localUri);
        if (string.IsNullOrEmpty(key))
            return -1;
        lock (_lock)
            return _assetRecords.TryGetValue(key!, out var record) ? record.FileSize : -1;
    }

    public byte[]? KeyForPath(string path)
    {
        if (string.IsNullOrEmpty(path))
            return null;
        lock (_lock)
            return _byPath.TryGetValue(PathKey(path), out var record) ? record.EncryptionKey : null;
    }

    public bool OwnsPath(string path)
    {
        if (string.IsNullOrEmpty(path))
            return false;
        lock (_lock)
            return _byPath.ContainsKey(PathKey(path));
    }

    // variant machinery only takes local:// bases, so a fetched cloud asset is addressed this way -xlinka
    public string? UriForHash(string? hash)
    {
        if (string.IsNullOrEmpty(hash))
            return null;
        lock (_lock)
        {
            if (_assetRecords.TryGetValue(hash!, out var record) && File.Exists(record.FilePath))
            {
                record.LastUsedUtc = DateTime.UtcNow;
                return $"local://{_machineId}/{hash}";
            }
        }
        return null;
    }

    public string GetTempFilePath(string extension = null!)
    {
        var fileName = Guid.NewGuid().ToString("N");
        if (!string.IsNullOrEmpty(extension))
        {
            if (!extension.StartsWith("."))
                extension = "." + extension;
            fileName += extension;
        }
        return Path.Combine(GetTempPath(), fileName);
    }

    public void CleanupTempFiles(TimeSpan maxAge = default)
    {
        if (maxAge == default)
            maxAge = TimeSpan.FromHours(24);

        var tempPath = GetTempPath();
        if (!Directory.Exists(tempPath))
            return;

        var cutoff = DateTime.UtcNow - maxAge;
        foreach (var file in Directory.GetFiles(tempPath))
        {
            try
            {
                if (File.GetLastWriteTimeUtc(file) < cutoff)
                {
                    File.Delete(file);
                }
            }
            catch { }
        }
        foreach (var folder in Directory.GetDirectories(tempPath))
        {
            try
            {
                if (Directory.GetLastWriteTimeUtc(folder) < cutoff)
                    Directory.Delete(folder, recursive: true);
            }
            catch { }
        }
    }

    public IReadOnlyList<LocalAssetRecord> GetAllRecords()
    {
        lock (_lock)
        {
            return new List<LocalAssetRecord>(_assetRecords.Values);
        }
    }

    private string GetDefaultBasePath()
    {
        return Lumora.Core.Persistence.PathResolver.Resolve("LocalDB");
    }

    private string GetAssetCachePath() => Path.Combine(_cacheRoot, "Assets");
    private string GetTempPath() => Path.Combine(_cacheRoot, "Temp");

    // this machines GPU stack only, never content-addressed or transferred. deleting it just costs a recompress -xlinka
    public string GetGpuCachePath()
    {
        var path = Path.Combine(_cacheRoot, "GpuCache");
        try { Directory.CreateDirectory(path); } catch { /* first use recreates it */ }
        return path;
    }

    public string GetMeshCachePath()
    {
        var path = Path.Combine(_cacheRoot, "MeshLod");
        try { Directory.CreateDirectory(path); } catch { /* first use recreates it */ }
        return path;
    }

    // built collider shapes for this machines engine build, see ShapeBuildCache
    public string GetShapeCachePath()
    {
        var path = Path.Combine(_cacheRoot, "Shapes");
        try { Directory.CreateDirectory(path); } catch { /* first use recreates it */ }
        return path;
    }

    private string GetOrCreateMachineId()
    {
        // local:// URIs must carry the id stamped on User.MachineID, the transferer works out the owning peer from it
        // base64url so no '/' messes up URI parsing. read case-sensitively from the URI's original string
        try
        {
            var identityId = Lumora.Core.Security.MachineIdentity.Local.MachineId;
            if (!string.IsNullOrEmpty(identityId))
                return identityId;
        }
        catch (Exception ex)
        {
            Logger.Warn($"LocalDB: machine identity unavailable, using a local fallback id: {ex.Message}");
        }

        // fallback is a stable random id persisted next to the cache
        var idPath = Path.Combine(_basePath, ".machine_id");
        try
        {
            Directory.CreateDirectory(_basePath);

            if (File.Exists(idPath))
            {
                return File.ReadAllText(idPath).Trim();
            }

            var id = Guid.NewGuid().ToString("N").Substring(0, 16);
            File.WriteAllText(idPath, id);
            return id;
        }
        catch
        {
            return Guid.NewGuid().ToString("N").Substring(0, 16);
        }
    }

    // WRITING SEALED FILES
    // fresh random name per write, file and record key come from one write so races only pick the winning record
    // a retired file is deleted later so a reader that just looked it up can still open it -xlinka

    private readonly Dictionary<string, Task<string>> _writes = new(StringComparer.Ordinal);

    private Task<string> OneWrite(string key, Func<Task<string>> write)
    {
        Task<string> task;
        lock (_writes)
        {
            if (_writes.TryGetValue(key, out var running) && !running.IsCompleted)
                return running;
            task = Task.Run(write);
            _writes[key] = task;
        }
        _ = task.ContinueWith(_ =>
        {
            lock (_writes)
            {
                if (_writes.TryGetValue(key, out var kept) && kept == task)
                    _writes.Remove(key);
            }
        }, TaskScheduler.Default);
        return task;
    }

    private string NewCachePath() => Path.Combine(GetAssetCachePath(), Guid.NewGuid().ToString("N"));

    // sealed unless it's a video this platform keeps plain, null key = plain
    private async Task<(string Path, byte[]? Key)> StoreBytesAsync(byte[] data)
    {
        if (!StaysPlain(data.AsSpan(0, System.Math.Min(data.Length, TheoraHeadBytes))))
            return await SealBytesAsync(data).ConfigureAwait(false);
        var temp = GetTempFilePath();
        try
        {
            await File.WriteAllBytesAsync(temp, data).ConfigureAwait(false);
            var target = NewCachePath();
            File.Move(temp, target);
            return (target, null);
        }
        catch
        {
            TryDelete(temp);
            throw;
        }
    }

    private async Task<(string Path, byte[]? Key, long Size)> CopyPlainAsync(string source)
    {
        var temp = GetTempFilePath();
        try
        {
            await Task.Run(() => File.Copy(source, temp)).ConfigureAwait(false);
            var target = NewCachePath();
            File.Move(temp, target);
            return (target, null, new FileInfo(target).Length);
        }
        catch
        {
            TryDelete(temp);
            throw;
        }
    }

    private static byte[] SealedHead(string path, byte[] key)
    {
        using var stream = SealedFile.OpenRead(path, key);
        var head = new byte[(int)System.Math.Min(stream.Length, TheoraHeadBytes)];
        stream.ReadExactly(head);
        return head;
    }

    private async Task<(string Path, byte[] Key)> SealBytesAsync(byte[] data)
    {
        var key = SealedKeys.NewKey();
        var temp = GetTempFilePath();
        try
        {
            await SealedFile.WriteAllBytesAsync(temp, data, key).ConfigureAwait(false);
            var target = NewCachePath();
            File.Move(temp, target);
            return (target, key);
        }
        catch
        {
            TryDelete(temp);
            throw;
        }
    }

    // streams into a sealed cache file 1 MB at a time so a big model import never sits whole in memory. returns the
    // plaintext length
    private async Task<(string Path, byte[]? Key, long Size)> SealFileAsync(string source)
    {
        var key = SealedKeys.NewKey();
        var temp = GetTempFilePath();
        try
        {
            long size;
            await using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 1,
                FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                var output = new SealedWriteStream(new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 1,
                    FileOptions.Asynchronous), key, leaveOpen: false);
                await using (output.ConfigureAwait(false))
                {
                    await input.CopyToAsync(output, 1 << 20).ConfigureAwait(false);
                    size = output.Length;
                    await output.CompleteAsync().ConfigureAwait(false);
                }
            }
            var target = NewCachePath();
            File.Move(temp, target);
            return (target, key, size);
        }
        catch
        {
            TryDelete(temp);
            throw;
        }
    }

    private static void TryDelete(string? path)
    {
        if (string.IsNullOrEmpty(path))
            return;
        try { File.Delete(path); } catch { /* the stray sweep gets it */ }
    }

    private static readonly TimeSpan RetireDelay = TimeSpan.FromMinutes(2);

    private void Retire(string? path)
    {
        if (string.IsNullOrEmpty(path) || !IsInAssetCache(path))
            return;
        _ = Task.Delay(RetireDelay).ContinueWith(_ =>
        {
            lock (_lock)
            {
                // named again since, re-root or re-import of the same file, so keep it
                if (_byPath.ContainsKey(PathKey(path!)))
                    return;
            }
            TryDelete(path);
        }, TaskScheduler.Default);
    }

    // under _lock. returns the cache file it replaced, if that was a different one
    private string? PutLocked(LocalAssetRecord record)
    {
        string? replaced = null;
        if (_assetRecords.TryGetValue(record.Hash, out var old) && !string.IsNullOrEmpty(old.FilePath))
        {
            var oldKey = PathKey(old.FilePath);
            if (_byPath.TryGetValue(oldKey, out var holder) && holder == old)
                _byPath.Remove(oldKey);
            if (!string.Equals(old.FilePath, record.FilePath, StringComparison.OrdinalIgnoreCase))
                replaced = old.FilePath;
        }
        _assetRecords[record.Hash] = record;
        if (!string.IsNullOrEmpty(record.FilePath))
            _byPath[PathKey(record.FilePath)] = record;
        return replaced;
    }

    // under _lock
    private bool DropLocked(string key, out LocalAssetRecord? record)
    {
        if (!_assetRecords.Remove(key, out record))
            return false;
        if (!string.IsNullOrEmpty(record.FilePath))
        {
            var pathKey = PathKey(record.FilePath);
            if (_byPath.TryGetValue(pathKey, out var holder) && holder == record)
                _byPath.Remove(pathKey);
        }
        return true;
    }

    // records hold absolute paths spelled however the data folder was spelled that run
    private static string PathKey(string path)
    {
        try
        {
            return Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }

    // READING

    // decrypted bytes, pre-sealing files come back as is. null when the address doesn't resolve or the file won't
    // open
    // a received file that fails its seal is dropped so the next load refetches instead of failing on the same bytes
    // forever -xlinka
    public async Task<byte[]?> ReadAssetBytesAsync(string localUri)
    {
        var record = Touch(localUri);
        if (record == null || string.IsNullOrEmpty(record.FilePath) || !File.Exists(record.FilePath))
            return null;

        try
        {
            return await AssetFiles.ReadAllBytesAsync(record.FilePath, record.EncryptionKey).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception ex) when (ex is CryptographicException or InvalidDataException or EndOfStreamException)
        {
            Unreadable(record, ex);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logger.Error($"LocalDB: could not read cached asset '{localUri}': {ex.Message}");
            return null;
        }
    }

    // seekable plaintext stream for streaming readers like video, font tables or sending to a peer. null when the
    // address doesnt resolve
    public Stream? OpenRead(string localUri)
    {
        var record = Touch(localUri);
        if (record == null || string.IsNullOrEmpty(record.FilePath) || !File.Exists(record.FilePath))
            return null;
        try
        {
            return AssetFiles.Open(record.FilePath, record.EncryptionKey);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception ex) when (ex is CryptographicException or InvalidDataException or EndOfStreamException)
        {
            Unreadable(record, ex);
            return null;
        }
    }

    private void Unreadable(LocalAssetRecord record, Exception ex)
    {
        Logger.Error($"LocalDB: cached asset '{record.Hash}' does not open ({ex.Message})");
        if (!record.Received)
            return;
        bool dropped;
        lock (_lock)
            dropped = _assetRecords.TryGetValue(record.Hash, out var current) && current == record && DropLocked(record.Hash, out _);
        if (!dropped)
            return;
        TryDelete(record.FilePath);
        _ = SaveAssetRecordsAsync();
    }

    // SEALING OLDER FILES
    // safe at every step, sealed copy under a new name, record moves, index written, old file retired last
    // a stop before the index write leaves an unnamed sealed file, after it the old file, and the stray sweep takes both -xlinka

    // records still to seal that this pass hasn't tried yet
    private List<LocalAssetRecord> Unsealed(HashSet<string> tried)
    {
        var list = new List<LocalAssetRecord>();
        lock (_lock)
        {
            foreach (var record in _assetRecords.Values)
            {
                if (record.EncryptionKey == null && !tried.Contains(record.Hash) && IsInAssetCache(record.FilePath))
                    list.Add(record);
            }
        }
        return list;
    }

    // index is the whole store so rewriting it per file would eat the whole pass
    // old files stay till the index write that drops them
    private const int SealsPerIndexWrite = 64;

    public async Task<(int Sealed, long Bytes)> SealOlderFilesAsync(Func<long, Task> pace, CancellationToken ct)
    {
        await Ready.ConfigureAwait(false);
        int count = 0;
        long bytes = 0;
        var tried = new HashSet<string>(StringComparer.Ordinal);
        var unnamed = new List<string>();
        if (KeepsTheoraPlain)
            count += await UnsealTheoraAsync(unnamed, pace, ct).ConfigureAwait(false);
        while (!ct.IsCancellationRequested)
        {
            var batch = Unsealed(tried);
            if (batch.Count == 0)
                break;
            foreach (var record in batch)
            {
                if (ct.IsCancellationRequested)
                    break;
                tried.Add(record.Hash);
                if (!File.Exists(record.FilePath))
                    continue;
                try
                {
                    var oldPath = record.FilePath;
                    if (KeepsTheoraPlain && MayBeTheora(ExtensionOf(record))
                        && IsTheoraVideo(await ReadHeadAsync(oldPath, TheoraHeadBytes).ConfigureAwait(false)))
                        continue;
                    long size = await SealOneAsync(record, SealInPlaceAsync).ConfigureAwait(false);
                    if (size < 0)
                        continue;
                    unnamed.Add(oldPath);
                    count++;
                    bytes += size;
                    if (unnamed.Count >= SealsPerIndexWrite)
                        await WriteIndexThenRetire(unnamed).ConfigureAwait(false);
                    await pace(size).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    Logger.Warn($"LocalDB: could not seal cached asset '{record.Hash}' yet: {ex.Message}");
                }
            }
        }
        await WriteIndexThenRetire(unnamed).ConfigureAwait(false);
        if (!ct.IsCancellationRequested)
            SweepStrays();
        return (count, bytes);
    }

    private async Task WriteIndexThenRetire(List<string> unnamed)
    {
        if (unnamed.Count == 0)
            return;
        if (await SaveAssetRecordsAsync().ConfigureAwait(false))
        {
            foreach (var path in unnamed)
                Retire(path);
        }
        unnamed.Clear();
    }

    private async Task<int> UnsealTheoraAsync(List<string> unnamed, Func<long, Task> pace, CancellationToken ct)
    {
        var sealedVideos = new List<LocalAssetRecord>();
        lock (_lock)
        {
            foreach (var record in _assetRecords.Values)
            {
                if (record.EncryptionKey != null && IsInAssetCache(record.FilePath) && MayBeTheora(ExtensionOf(record)))
                    sealedVideos.Add(record);
            }
        }
        int count = 0;
        foreach (var record in sealedVideos)
        {
            if (ct.IsCancellationRequested)
                break;
            try
            {
                if (!File.Exists(record.FilePath) || !IsTheoraVideo(SealedHead(record.FilePath, record.EncryptionKey!)))
                    continue;
                var oldPath = record.FilePath;
                long size = await SealOneAsync(record, UnsealInPlaceAsync).ConfigureAwait(false);
                if (size < 0)
                    continue;
                unnamed.Add(oldPath);
                count++;
                await pace(size).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or CryptographicException or InvalidDataException)
            {
                Logger.Warn($"LocalDB: could not open up stored video '{record.Hash}' yet: {ex.Message}");
            }
        }
        return count;
    }

    private async Task<long> UnsealInPlaceAsync(LocalAssetRecord record)
    {
        lock (_lock)
        {
            if (!_assetRecords.TryGetValue(record.Hash, out var current) || current != record || record.EncryptionKey == null)
                return -1;
        }
        var temp = GetTempFilePath();
        string newPath;
        try
        {
            await using (var source = SealedFile.OpenRead(record.FilePath, record.EncryptionKey))
            await using (var target = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.Asynchronous))
                await source.CopyToAsync(target, 1 << 20).ConfigureAwait(false);
            newPath = NewCachePath();
            File.Move(temp, newPath);
        }
        catch
        {
            TryDelete(temp);
            throw;
        }

        var plainRecord = record.Copy();
        plainRecord.FilePath = newPath;
        plainRecord.Encrypted = false;
        plainRecord.EncryptionKey = null;
        plainRecord.Extension = ExtensionOf(record);
        lock (_lock)
        {
            if (!_assetRecords.TryGetValue(record.Hash, out var current) || current != record)
            {
                TryDelete(newPath);
                return -1;
            }
            PutLocked(plainRecord);
        }
        Interlocked.Increment(ref _recordsChanged);
        return plainRecord.FileSize;
    }

    // plaintext bytes moved, -1 if the record changed under the pass or another write of the same address is running,
    // a later pass gets it
    private async Task<long> SealOneAsync(LocalAssetRecord record, Func<LocalAssetRecord, Task<long>> work)
    {
        var turn = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_writes)
        {
            if (_writes.TryGetValue(record.Hash, out var running) && !running.IsCompleted)
                return -1;
            _writes[record.Hash] = turn.Task;
        }
        try
        {
            return await work(record).ConfigureAwait(false);
        }
        finally
        {
            lock (_writes)
            {
                if (_writes.TryGetValue(record.Hash, out var kept) && kept == turn.Task)
                    _writes.Remove(record.Hash);
            }
            turn.TrySetResult(record.LocalUri);
        }
    }

    private async Task<long> SealInPlaceAsync(LocalAssetRecord record)
    {
        lock (_lock)
        {
            if (!_assetRecords.TryGetValue(record.Hash, out var current) || current != record)
                return -1;
        }
        string oldPath = record.FilePath;
        string newPath;
        byte[]? key;
        long size;
        if (LocalEncryption.IsEncrypted(await ReadHeadAsync(oldPath, 4).ConfigureAwait(false)))
        {
            var plain = LocalEncryption.Decrypt(await File.ReadAllBytesAsync(oldPath).ConfigureAwait(false));
            (newPath, key) = await SealBytesAsync(plain).ConfigureAwait(false);
            size = plain.LongLength;
        }
        else
        {
            (newPath, key, size) = await SealFileAsync(oldPath).ConfigureAwait(false);
        }

        var sealedRecord = record.Copy();
        sealedRecord.FilePath = newPath;
        sealedRecord.Encrypted = true;
        sealedRecord.EncryptionKey = key;
        sealedRecord.Extension = ExtensionOf(record);
        sealedRecord.FileSize = size;
        lock (_lock)
        {
            if (!_assetRecords.TryGetValue(record.Hash, out var current) || current != record)
            {
                TryDelete(newPath);
                return -1;
            }
            PutLocked(sealedRecord);
        }
        Interlocked.Increment(ref _recordsChanged);
        return size;
    }

    private static async Task<byte[]> ReadHeadAsync(string path, int count)
    {
        var head = new byte[count];
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 1, FileOptions.Asynchronous);
        int got = await file.ReadAtLeastAsync(head, head.Length, throwOnEndOfStream: false).ConfigureAwait(false);
        return got == head.Length ? head : head.AsSpan(0, got).ToArray();
    }

    // never on an index that didnt read, every file would look unnamed
    // the one-day age keeps it off a file another instance on this folder just wrote
    private void SweepStrays()
    {
        if (!_recordsSound)
            return;
        var cutoff = DateTime.UtcNow - TimeSpan.FromDays(1);
        int removed = 0;
        try
        {
            foreach (var file in Directory.EnumerateFiles(GetAssetCachePath()))
            {
                bool named;
                lock (_lock)
                    named = _byPath.ContainsKey(PathKey(file));
                if (named)
                    continue;
                try
                {
                    if (File.GetLastWriteTimeUtc(file) >= cutoff)
                        continue;
                    File.Delete(file);
                    removed++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logger.Warn($"LocalDB: could not sweep the asset folder: {ex.Message}");
        }
        if (removed > 0)
            Logger.Log($"LocalDB: swept {removed} unnamed file(s) from the asset folder");
    }

    private static async Task<string> ComputeFileHashAsync(string filePath)
    {
        var hashBytes = await Task.Run(() =>
        {
            using var stream = File.OpenRead(filePath);
            return SHA256.HashData(stream);
        }).ConfigureAwait(false);
        return Convert.ToHexString(hashBytes).ToLower();
    }

    private static string ComputeBytesHash(byte[] data)
    {
        using var sha256 = SHA256.Create();
        var hashBytes = sha256.ComputeHash(data);
        return Convert.ToHexString(hashBytes).ToLower();
    }

    private async Task LoadAssetRecordsAsync()
    {
        var recordsPath = Path.Combine(_basePath, "records.json");
        if (!DurableFile.Exists(recordsPath))
            return;

        try
        {
            // fall back to the previous saved copy if encrypted or legacy records cannot be read - xlinka
            List<LocalAssetRecord>? records = null;
            string? from = null;
            await Task.Run(() => DurableFile.Read(recordsPath,
                raw => (records = JsonSerializer.Deserialize<List<LocalAssetRecord>>(Encoding.UTF8.GetString(LocalEncryption.Decrypt(raw)))) != null,
                out from)).ConfigureAwait(false);
            if (records == null)
            {
                _recordsSound = false;
                Logger.Warn("LocalDB: no readable records store, not even its backup");
                return;
            }
            // a save behind, files newer than that copy have no record yet, so nothing gets swept as a stray
            if (!string.Equals(from, recordsPath, StringComparison.Ordinal))
            {
                _recordsSound = false;
                Logger.Warn($"LocalDB: records store was unreadable, loaded the copy from {Path.GetFileName(from)}");
            }

            int filedByMachine = 0;
            lock (_lock)
            {
                string assetDir = GetAssetCachePath();
                foreach (var record in records)
                {
                    if (string.IsNullOrEmpty(record.Hash))
                        continue;
                    // older records from before derived files were filed by machine. one a peer sent goes under the
                    // machine it came from, its address, one with no address under no machine
                    // runs on every load so theres nothing to wipe
                    if (string.IsNullOrEmpty(record.Table) && record.Received && record.Hash.IndexOf(PeerSeparator) < 0
                        && FromPeer(record.LocalUri ?? string.Empty, record.Hash, received: true))
                    {
                        record.Hash = PeerKey(record.Hash, MachineOf(record.LocalUri));
                        filedByMachine++;
                    }
                    if (!string.IsNullOrEmpty(record.Table))
                    {
                        _rows[RowKey(record.Table, record.Hash)] = record;
                        continue;
                    }
                    // records carry absolute paths and the db folder can move so re-root a path outside the asset
                    // folder by file name -xlinka
                    if (!string.IsNullOrEmpty(record.FilePath)
                        && !record.FilePath.StartsWith(assetDir, StringComparison.OrdinalIgnoreCase))
                    {
                        string rerooted = Path.Combine(assetDir, Path.GetFileName(record.FilePath));
                        if (File.Exists(rerooted))
                            record.FilePath = rerooted;
                    }
                    PutLocked(record);
                }
            }

            Logger.Log($"LocalDB: Loaded {records.Count} asset records" + (filedByMachine > 0 ? $", {filedByMachine} derived file(s) from peers filed under their machine" : ""));
        }
        catch (Exception ex)
        {
            _recordsSound = false;
            Logger.Warn($"LocalDB: Failed to load records: {ex.Message}");
        }
    }

    // one write at a time with the snapshot taken in its own turn so an older one cant land on a newer one
    // written beside itself then moved over so a crash leaves one or the other whole. true once the change is on disk
    // always on the pool, twelve thousand plus records is over 50 ms to serialise and encrypt -xlinka
    private Task<bool> SaveAssetRecordsAsync()
    {
        long wanted = Interlocked.Increment(ref _recordsChanged);
        return Task.Run(() => WriteAssetRecordsAsync(wanted));
    }

    private static readonly JsonSerializerOptions RecordsJson = new();

    private async Task<bool> WriteAssetRecordsAsync(long wanted)
    {
        var recordsPath = Path.Combine(_basePath, "records.json");
        await _recordsGate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (Interlocked.Read(ref _recordsWritten) >= wanted)
                return true;

            List<LocalAssetRecord> snapshot;
            long version;
            lock (_lock)
            {
                version = Interlocked.Read(ref _recordsChanged);
                snapshot = new List<LocalAssetRecord>(_assetRecords.Count + _rows.Count);
                snapshot.AddRange(_assetRecords.Values);
                snapshot.AddRange(_rows.Values);
            }

            var json = JsonSerializer.SerializeToUtf8Bytes(snapshot, RecordsJson);
            // records store with the asset list, original paths and per-asset keys is encrypted at rest
            var bytes = LocalEncryption.Encrypt(json);
            // every asset's key is in here, so it reaches the disk before it replaces the old one and that stays as .bak
            await DurableFile.WriteAsync(recordsPath, bytes).ConfigureAwait(false);
            Interlocked.Exchange(ref _recordsWritten, version);
            return true;
        }
        catch (Exception ex)
        {
            Logger.Warn($"LocalDB: Failed to save records: {ex.Message}");
            return false;
        }
        finally
        {
            _recordsGate.Release();
        }
    }

    public void Dispose()
    {
        CleanupTempFiles(TimeSpan.FromHours(1));
    }
}

public class LocalAssetRecord
{
    public string Hash { get; set; } = null!;
    public string LocalUri { get; set; } = null!;
    public string FilePath { get; set; } = null!;
    public string OriginalPath { get; set; } = null!;
    public string OriginalFileName { get; set; } = null!;
    public DateTime ImportedAt { get; set; }
    // PLAINTEXT length, not the sealed size
    public long FileSize { get; set; }

    // readers go by the file header so a stale flag never decides how a file gets opened
    public bool Encrypted { get; set; }

    // random AES-256 key the file is sealed under. null for plain files, pre-sealing or an import kept in place
    // only ever stored inside the encrypted index
    public byte[]? EncryptionKey { get; set; }

    // filed format with its dot, sealed file names have none
    public string? Extension { get; set; }

    // false only between adopting a peer-gathered file under its URI hash and the background hash check
    // default true so older records and locally hashed bytes read back as settled
    public bool Verified { get; set; } = true;

    // true for refetchable files from a peer or the cloud, false for ones made or imported here
    // only received files get evicted to keep the cache in budget
    public bool Received { get; set; }

    // last time a load resolved this file, decides eviction order
    public DateTime LastUsedUtc { get; set; }

    public Dictionary<string, string> Metadata { get; set; } = new();

    // null for an asset. for a row from LocalDB.PutRowAsync its the table, Hash is the row id, Metadata its fields, no file
    public string? Table { get; set; }

    internal LocalAssetRecord Copy() => (LocalAssetRecord)MemberwiseClone();
}
