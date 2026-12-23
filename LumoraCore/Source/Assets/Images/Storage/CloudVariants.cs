// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Threading.Tasks;
using Lumora.Core.Logging;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Assets;

public interface ICloudVariantSource
{
    // empty when none, null when the service call failed
    Task<IReadOnlyList<VariantInfo>?> ListAsync(string hash);

    // blob by hash, or null bytes and the error
    Task<(byte[]? Bytes, string? Error)> FetchAsync(string hash);
}

public static class CloudVariants
{
    private static readonly Dictionary<string, Task<IReadOnlyDictionary<string, VariantInfo>?>> _listed = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, Task> _running = new(StringComparer.Ordinal);
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Task> _filing = new(StringComparer.Ordinal);

    public const string NotThere = "not there";
    private static readonly IReadOnlyDictionary<string, VariantInfo> Nothing = new Dictionary<string, VariantInfo>();
    private static readonly ICloudVariantSource EngineService = new ServiceSource(null);

    public static ICloudVariantSource SourceFor(LumoraClient? client) => new ServiceSource(client);

    // content hash of a lumora address, lowercased, no extension, null for anything else
    public static string? HashOf(Uri? url)
    {
        var named = url == null ? null : Persistence.CloudAssetPacker.HashOf(url.OriginalString);
        if (named == null)
            return null;
        int dot = named.IndexOf('.');
        if (dot >= 0)
            named = named.Substring(0, dot);
        if (named.Length != 64)
            return null;
        foreach (char c in named)
        {
            if (!char.IsAsciiHexDigit(c))
                return null;
        }
        return named.ToLowerInvariant();
    }

    // local address of a cloud texture, hash under this machines id. the original lands here on download, sidecar and
    // rungs derive from it
    public static string? BaseUri(LocalDB? db, string hash) => db == null ? null : $"local://{db.MachineId}/{hash}";

    // one request per hash per run, shared across loads. failures arent kept so a later load retries
    public static async Task<IReadOnlyDictionary<string, VariantInfo>> ListAsync(string hash, ICloudVariantSource? source = null)
    {
        Task<IReadOnlyDictionary<string, VariantInfo>?>? asking;
        lock (_listed)
        {
            if (!_listed.TryGetValue(hash, out asking))
            {
                var from = source ?? EngineService;
                asking = Task.Run(() => AskAsync(from, hash));
                _listed[hash] = asking;
            }
        }
        var listed = await asking.ConfigureAwait(false);
        if (listed == null)
        {
            lock (_listed)
            {
                if (_listed.TryGetValue(hash, out var kept) && kept == asking)
                    _listed.Remove(hash);
            }
        }
        return listed ?? Nothing;
    }

    // cached results only, never issues a request
    public static bool IsRegistered(string hash, TextureVariantId id)
    {
        lock (_listed)
        {
            return _listed.TryGetValue(hash, out var asking) && asking.IsCompletedSuccessfully
                && asking.Result is { } listed && listed.ContainsKey(id.Storage.Identifier);
        }
    }

    // an older upload can still serve its existing mip chain without pulling the full source
    // keep its real id so a later save can generate the smaller current encoding -xlinka
    public static TextureVariantId ReadableVariant(string hash, TextureVariantId id)
    {
        if (id.IsOriginal || id.Version != TextureVariantId.CurrentVersion || IsRegistered(hash, id))
            return id;
        var legacy = new TextureVariantId(id.MaxSize, id.Mipmaps, id.Compression, version: 1);
        return IsRegistered(hash, legacy) ? legacy : id;
    }

    // fetches the sidecar and files it under its derived address if there's no local metadata and the uploader
    // registered one
    // true when the metadata is here after
    public static async Task<bool> EnsureMetadataAsync(LocalDB db, string baseUri, string hash, ICloudVariantSource? source = null)
    {
        var sidecar = TextureVariantStore.GetMetadataUri(baseUri);
        if (sidecar == null)
            return false;
        if (db.Exists(sidecar) || TextureMetadata.ReadFrom(db.GetAssetMetadata(baseUri)) != null)
            return true;
        var listed = await ListAsync(hash, source).ConfigureAwait(false);
        return listed.TryGetValue(TextureVariantStore.MetadataSuffix, out var info)
            && await KeepAsync(db, baseUri, hash, TextureVariantStore.MetadataSuffix, info, source ?? EngineService).ConfigureAwait(false);
    }

    // JOINING
    // a joiner has the whole world in before anything asks for a picture, and every cloud picture then waits on
    // its list and sidecar before the first pixel. asked for the moment the address comes in, those round trips
    // overlap the join's own instead of stacking after it. tiny, so they cost the link nothing -xlinka
    public static void Prewarm(Uri? url)
    {
        var db = Engine.Current?.LocalDB;
        if (db == null || HashOf(url) is not { } hash || BuiltinAssetRegistry.ResUriFor(hash) != null)
            return;
        var baseUri = BaseUri(db, hash);
        if (baseUri == null || db.Exists(baseUri))
            return;
        using var ask = ContentAsk.Use(ContentUrgency.Lookup);
        _ = Task.Run(async () =>
        {
            try
            {
                await EnsureMetadataAsync(db, baseUri, hash).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Logger.Debug($"CloudVariants: early lookup of {Short(hash)} failed: {ex.Message}");
            }
        });
    }

    // registered rung's bytes, null if not registered or not downloaded whole
    // not filed here, the load files it once decoded, same as a rung from a peer
    public static Task<byte[]?> FetchVariantAsync(string hash, TextureVariantId id, ICloudVariantSource? source = null) =>
        FetchPartAsync(hash, id.Storage.Identifier, source);

    // any registered part by its id, same rules. one listed past maxBytes isn't fetched at all
    public static async Task<byte[]?> FetchPartAsync(string hash, string partId, ICloudVariantSource? source = null, long maxBytes = long.MaxValue)
    {
        var listed = await ListAsync(hash, source).ConfigureAwait(false);
        if (!listed.TryGetValue(partId, out var info) || info.Size > maxBytes)
            return null;
        var from = source ?? EngineService;
        using var ask = ContentAsk.Use(ContentAsk.Current.Urgency, null, info.Size);
        return await OnceAsync("blob:" + info.ResultHash,
            () => FetchCheckedAsync(from, info.ResultHash, $"{partId} of {Short(hash)}")).ConfigureAwait(false);
    }

    public static bool IsMissing(string hash) => Engine.Current?.ContentCache?.IsMissing(hash) ?? false;

    public static void Forget(Uri? url)
    {
        var hash = HashOf(url) ?? (url != null && (url.Scheme == Uri.UriSchemeHttp || url.Scheme == Uri.UriSchemeHttps)
            ? HashOf(new Uri(Persistence.CloudAssetPacker.CloudScheme + ":///" + System.IO.Path.GetFileName(url.AbsolutePath))) : null);
        if (hash == null)
            return;
        lock (_listed)
            _listed.Remove(hash);
        Engine.Current?.ContentCache?.ForgetMissing(hash);
    }

    // original goes into the database once here so the next load reads it from disk like a prefetched save
    // a blob already in the download cache, late parts fetched by LateCloudParts, isnt downloaded twice
    public static Task<byte[]?> FetchOriginalAsync(LocalDB? db, string hash, ICloudVariantSource? source = null)
    {
        if (IsMissing(hash))
            return Task.FromResult<byte[]?>(null);
        var from = source ?? EngineService;
        return OnceAsync("original:" + hash, async () =>
        {
            var bytes = source == null && Engine.Current?.ContentCache is { } cache
                ? await cache.GetCached(hash).ConfigureAwait(false) : null;
            bytes ??= await FetchCheckedAsync(from, hash, Short(hash)).ConfigureAwait(false);
            // filed beside the decode, hashing and sealing a big picture first only made the decode wait for it
            if (bytes != null && db != null)
            {
                var filing = db.SaveAssetAsync(bytes, ExtensionOf(bytes), received: true);
                _filing[hash] = filing;
                _ = filing.ContinueWith(_ => _filing.TryRemove(hash, out Task? _), TaskScheduler.Default);
            }
            return bytes;
        });
    }

    // done once the original fetched for this hash is filed in the database, at once when nothing is filing it
    public static Task FiledAsync(string hash)
    {
        if (!_filing.TryGetValue(hash, out var filing))
            return Task.CompletedTask;
        return filing.ContinueWith(_ => { }, TaskScheduler.Default);
    }

    public static async Task<bool> PrefetchAsync(LocalDB db, string hash, ICloudVariantSource source)
    {
        var baseUri = BaseUri(db, hash);
        if (baseUri == null)
            return false;
        var listed = await ListAsync(hash, source).ConfigureAwait(false);
        if (!listed.TryGetValue(TextureVariantStore.MetadataSuffix, out var sidecar))
            return false;
        foreach (int size in TextureLoadChain.LadderSizes)
        {
            var id = ReadableVariant(hash, new TextureVariantId(size, true, TextureCompressionKind.Block));
            if (!listed.TryGetValue(id.Identifier, out var rung))
                continue;
            return await KeepAsync(db, baseUri, hash, TextureVariantStore.MetadataSuffix, sidecar, source).ConfigureAwait(false)
                && await KeepAsync(db, baseUri, hash, id.Identifier, rung, source).ConfigureAwait(false);
        }
        return false;
    }

    private static async Task<IReadOnlyDictionary<string, VariantInfo>?> AskAsync(ICloudVariantSource source, string hash)
    {
        IReadOnlyList<VariantInfo>? variants;
        try
        {
            variants = await source.ListAsync(hash).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Logger.Warn($"CloudVariants: could not ask for the variants of {Short(hash)}: {ex.Message}");
            return null;
        }
        if (variants == null)
            return null;
        var byId = new Dictionary<string, VariantInfo>(StringComparer.Ordinal);
        foreach (var variant in variants)
        {
            if (variant != null && !string.IsNullOrEmpty(variant.VariantId) && !string.IsNullOrEmpty(variant.ResultHash))
                byId.TryAdd(variant.VariantId, variant);
        }
        return byId;
    }

    // fetch, check, file under the texture's derived address unless already there
    // a sidecar that doesn't parse or a rung that doesn't decode is dropped
    private static Task<bool> KeepAsync(LocalDB db, string baseUri, string hash, string suffix, VariantInfo info, ICloudVariantSource source)
    {
        var uri = LocalDB.DeriveUri(baseUri, suffix);
        if (uri == null)
            return Task.FromResult(false);
        if (db.Exists(uri))
            return Task.FromResult(true);
        // a sidecar is what every load of the texture waits on first, a rung kept ahead of time just rides along
        using var ask = ContentAsk.Use(suffix == TextureVariantStore.MetadataSuffix ? ContentUrgency.Lookup : ContentAsk.Current.Urgency,
            null, info.Size);
        return OnceAsync("keep:" + uri, async () =>
        {
            if (db.Exists(uri))
                return true;
            bool sidecar = suffix == TextureVariantStore.MetadataSuffix;
            var bytes = await FetchCheckedAsync(source, info.ResultHash, $"{suffix} of {Short(hash)}").ConfigureAwait(false);
            if (bytes == null)
                return false;
            if (sidecar ? TextureMetadata.FromSidecarBytes(bytes) == null : TextureVariantStore.Decode(bytes) == null)
            {
                Logger.Warn($"CloudVariants: the {suffix} registered for {Short(hash)} does not read as one; not kept");
                return false;
            }
            var kept = await db.SaveDerivedAssetAsync(baseUri, suffix, bytes,
                sidecar ? TextureVariantStore.MetadataExtension : TextureVariantStore.VariantExtension, received: true).ConfigureAwait(false);
            return kept != null;
        });
    }

    // dedupe by key, two descriptors of one texture load side by side and two writers on one file fail on Windows
    // because of course they do
    private static Task<T> OnceAsync<T>(string key, Func<Task<T>> work)
    {
        lock (_running)
        {
            if (_running.TryGetValue(key, out var running))
                return (Task<T>)running;
            var task = Task.Run(work);
            _running[key] = task;
            _ = task.ContinueWith(_ =>
            {
                lock (_running)
                {
                    if (_running.TryGetValue(key, out var kept) && kept == task)
                        _running.Remove(key);
                }
            }, TaskScheduler.Default);
            return task;
        }
    }

    // content addressed, bytes that dont hash to the name they were fetched by are never used or kept
    private static async Task<byte[]?> FetchCheckedAsync(ICloudVariantSource source, string hash, string what)
    {
        (byte[]? Bytes, string? Error) fetched;
        try
        {
            fetched = await source.FetchAsync(hash).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            fetched = (null, ex.Message);
        }
        if (fetched.Bytes == null || fetched.Bytes.Length == 0)
        {
            if (fetched.Error == NotThere)
            {
                int answers = Engine.Current?.ContentCache?.NoteMissing(hash) ?? 1;
                if (answers == 1)
                    Logger.Debug($"CloudVariants: {what} is not on the service; next ask in {ContentCache.WaitAfter(1).TotalSeconds:0} s, then less often");
                return null;
            }
            Logger.Warn($"CloudVariants: {what} did not come down: {fetched.Error ?? "no answer"}");
            return null;
        }
        if (!string.Equals(Convert.ToHexString(SHA256.HashData(fetched.Bytes)), hash, StringComparison.OrdinalIgnoreCase))
        {
            Logger.Warn($"CloudVariants: {what} came down as bytes its hash does not name; not used");
            return null;
        }
        return fetched.Bytes;
    }

    // database gets a blob's kind only from the extension it is filed under
    private static string ExtensionOf(byte[] bytes) => bytes switch
    {
        [0x89, 0x50, 0x4E, 0x47, ..] => ".png",
        [0xFF, 0xD8, ..] => ".jpg",
        [0x52, 0x49, 0x46, 0x46, _, _, _, _, 0x57, 0x45, 0x42, 0x50, ..] => ".webp",
        [0x47, 0x49, 0x46, 0x38, ..] => ".gif",
        [0x42, 0x4D, ..] => ".bmp",
        [0x23, 0x3F, ..] => ".hdr",
        [0x76, 0x2F, 0x31, 0x01, ..] => ".exr",
        [0x49, 0x49, 0x2A, 0x00, ..] or [0x4D, 0x4D, 0x00, 0x2A, ..] => ".tif",
        _ => ".bin",
    };

    private static string Short(string hash) => hash.Length > 12 ? hash.Substring(0, 12) : hash;

    private sealed class ServiceSource : ICloudVariantSource
    {
        private readonly LumoraClient? _client;

        public ServiceSource(LumoraClient? client) => _client = client;

        private LumoraClient? Client => _client ?? Engine.Current?.CDNClient;

        public async Task<IReadOnlyList<VariantInfo>?> ListAsync(string hash)
        {
            var client = Client;
            if (client == null)
                return null;
            var listed = await client.ListVariants(hash).ConfigureAwait(false);
            // hash unknown to the service = nothing registered, kept like any other result
            if (listed.Failed && listed.Status is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.Gone)
                return new List<VariantInfo>();
            return listed.Failed ? null : listed.Data ?? new List<VariantInfo>();
        }

        public async Task<(byte[]? Bytes, string? Error)> FetchAsync(string hash)
        {
            var client = Client;
            if (client == null)
                return (null, "there is no content service to ask");
            var fetched = await client.FetchContent(hash).ConfigureAwait(false);
            if (fetched.Failed && fetched.Status is System.Net.HttpStatusCode.NotFound or System.Net.HttpStatusCode.Gone)
                return (null, NotThere);
            return fetched.Failed || fetched.Data == null ? (null, fetched.Message ?? "no answer") : (fetched.Data, null);
        }
    }
}
