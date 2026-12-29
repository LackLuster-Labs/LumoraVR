// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Lumora.Core.Assets;
using Lumora.Nexus.Cloud.Cdn;
using Lumora.Script;

namespace Lumora.Core.Persistence;

public sealed class CloudAssetEntry
{
    public string Hash = "";
    public string Name = "";
    public string Extension = "";
    public string Type = "other";
    public long SizeBytes;
    // local:// address it was uploaded from, when it came from this machine
    public string LocalUri = "";
}

public static class CloudAssetPacker
{
    public const string ManifestKey = "CloudAssets";
    public const string CloudScheme = "lumora";

    // files a sync uploads at once. each is a few round trips mostly waiting on the service, one at a time leaves a
    // fast line idle -xlinka
    public const int UploadWidth = 8;

    // files up to 32 MB go up ahead and together, bigger ones one at a time so a save with a few large videos never
    // holds them all in memory
    private const long AheadLimit = 32L * 1024 * 1024;

    public static Task<List<CloudAssetEntry>> PackAsync(DataTreeDictionary root, Func<string, Task<(string? Hash, string? Error)>> upload,
        LocalDB? db, List<string>? problems = null, List<string>? dropped = null)
    {
        var packing = new Packing(async (_, path) =>
        {
            var (hash, error) = await upload(path).ConfigureAwait(false);
            long size = 0;
            try { size = new FileInfo(path).Length; } catch { }
            return (hash, size, error);
        }, db);
        return PackAsync(root, packing, problems, dropped, null, null, null, 1, default);
    }

    // the list is all the store keeps an items files by, a part left off gets deleted once nothing else lists it
    // so tree-named cloud parts go on it. no local copy = stays listed, save proceeds, named in lost -xlinka
    public static Task<List<CloudAssetEntry>> PackAsync(DataTreeDictionary root, ICloudUploadSink sink, LocalDB db,
        Func<IReadOnlyList<string>, CancellationToken, Task<IReadOnlyCollection<string>?>>? missing, List<string>? problems,
        List<string>? dropped, CancellationToken ct, List<string>? lost = null, ContentCache? cache = null)
    {
        var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var packing = new Packing(async (source, path) =>
        {
            ct.ThrowIfCancellationRequested();
            var bytes = await db.ReadAssetBytesAsync(source).ConfigureAwait(false);
            if (bytes == null)
                return (null, 0L, "could not be read on this machine");
            var hash = ContentHash.FromBytes(bytes);
            if (present.Contains(hash))
                return (hash, bytes.LongLength, null);
            var (stored, error) = await sink.StoreAsync(bytes, db.GetExtension(source), ct).ConfigureAwait(false);
            return (stored, bytes.LongLength, error);
        }, db)
        { Cache = cache, CompactTextures = true, Token = ct };
        return PackAsync(root, packing, problems, dropped, lost, missing == null ? null : async asked =>
        {
            var lacking = await missing(asked, ct).ConfigureAwait(false);
            if (lacking == null)
                return null;
            var gone = new HashSet<string>(lacking, StringComparer.OrdinalIgnoreCase);
            foreach (var key in asked)
            {
                if (!gone.Contains(key))
                    present.Add(key);
            }
            return gone;
        }, async hash =>
        {
            ct.ThrowIfCancellationRequested();
            var (bytes, extension, localUri) = await LocalCopyAsync(db, cache, hash, ct).ConfigureAwait(false);
            if (bytes == null)
                return Restore.NotHere;
            var (stored, error) = await sink.StoreAsync(bytes, extension, ct).ConfigureAwait(false);
            return stored == null
                ? Restore.Refused(error ?? "no answer")
                : new Restore(true, bytes.LongLength, extension, localUri, null);
        }, UploadWidth, ct);
    }

    // accept a local database or download-cache copy only when its bytes match the hash.
    // keep the database extension when available; cache files need format detection - xlinka
    public static async Task<(byte[]? Bytes, string Extension, string? LocalUri)> LocalCopyAsync(LocalDB? db, ContentCache? cache,
        string hash, CancellationToken ct = default)
    {
        hash = hash.ToLowerInvariant();
        if (db?.UriForHash(hash) is { } uri)
        {
            var bytes = await db.ReadAssetBytesAsync(uri).ConfigureAwait(false);
            if (bytes != null && ContentHash.FromBytes(bytes) == hash)
                return (bytes, KnownExtension(db.GetExtension(uri)) is { Length: > 0 } filed ? filed : SignedAs(bytes), uri);
        }
        if (cache != null && await cache.GetCached(hash, ct).ConfigureAwait(false) is { } cached)
            return (cached, SignedAs(cached), null);
        return (null, string.Empty, null);
    }

    private const string UnknownExtension = ".bin";

    private static string KnownExtension(string? path)
    {
        var extension = string.IsNullOrEmpty(path) ? string.Empty : Path.GetExtension(path) ?? string.Empty;
        return string.Equals(extension, UnknownExtension, StringComparison.OrdinalIgnoreCase) ? string.Empty : extension;
    }

    // only formats that open with a proper signature, a guess off two bytes would file junk as a picture
    private static string SignedAs(ReadOnlySpan<byte> bytes) => MeshDecoder.FormatOf(bytes) ?? string.Empty;

    private readonly record struct Restore(bool Here, long Size, string Extension, string? LocalUri, string? Error)
    {
        public static Restore NotHere => new(false, 0, string.Empty, null, null);
        public static Restore Refused(string error) => new(true, 0, string.Empty, null, error);
    }

    public static async Task<(List<string> Missing, long LocalBytes)> CheckFilesAsync(DataTreeDictionary root, LocalDB db)
    {
        var packing = new Packing((_, _) => Task.FromResult<(string?, long, string?)>((null, 0L, "not sent")), db);
        await FindAsync(root, packing).ConfigureAwait(false);
        var named = new List<string>(packing.Missing.Count);
        if (packing.Missing.Count > 0)
        {
            var uses = new Dictionary<string, string>(StringComparer.Ordinal);
            DescribeUses(root, null, null, uses);
            foreach (var uri in packing.Missing)
                named.Add(packing.NameOf(uri, uses));
        }
        return (named, packing.FoundBytes());
    }

    // every local file the tree names, as a URL or an open script node constant
    private static async Task<(List<string> Locals, List<(DataTreeDictionary Entry, string Uri)> Constants)> FindAsync(
        DataTreeDictionary root, Packing packing)
    {
        var locals = new List<string>();
        CollectUrls(root, "local", locals);

        // an open script graph keeps its constants on its node slots, each the JSON of one value
        var constants = new List<(DataTreeDictionary Entry, string Uri)>();
        var entries = new List<(DataTreeDictionary Entry, string? Node)>();
        CollectNodeValues(root, null, entries);
        foreach (var (entry, node) in entries)
        {
            if (entry.TryGetNode("Json") is not DataTreeValue { IsUrl: false, Value: string } json)
                continue;
            GraphValue value;
            try
            {
                value = GraphValue.ParseJson(json.Extract<string>());
            }
            catch (GraphFormatException)
            {
                continue;
            }
            if (value.Kind != GraphValueKind.String)
                continue;
            var where = node != null ? $"a file named on the node \"{node}\"" : "a file named on a script node";
            // a cloud address typed in is a part from an earlier save, keep it as is
            if (IsCloudAddress(value.String))
            {
                packing.Cloud.Add(value.String!);
                packing.NameIn(value.String!, where);
                continue;
            }
            if (!IsLocalAddress(value.String))
                continue;
            constants.Add((entry, value.String!));
            packing.NameIn(value.String!, where);
        }

        foreach (var uri in locals)
            await packing.FindAsync(uri).ConfigureAwait(false);
        foreach (var (_, uri) in constants)
            await packing.FindAsync(uri).ConfigureAwait(false);
        return (locals, constants);
    }

    private static async Task<List<CloudAssetEntry>> PackAsync(DataTreeDictionary root, Packing packing, List<string>? problems,
        List<string>? dropped, List<string>? lost, Func<IReadOnlyList<string>, Task<IReadOnlyCollection<string>?>>? ask,
        Func<string, Task<Restore>>? restore, int width, CancellationToken ct)
    {
        var earlier = new Dictionary<string, CloudAssetEntry>(StringComparer.Ordinal);
        foreach (var entry in ReadManifest(root))
        {
            if (PartOf(entry.Hash) is { } part)
                earlier.TryAdd(part, entry);
        }
        var (locals, constants) = await FindAsync(root, packing).ConfigureAwait(false);
        var stored = await StoredPartsAsync(root, packing, earlier.Keys).ConfigureAwait(false);

        HashSet<string>? absent = null;
        if (ask != null)
        {
            var asked = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var uri in packing.Found)
            {
                var source = packing.SourceOf(uri);
                var key = source.Substring(source.IndexOf('/', 8) + 1);
                if (IsContentHash(key) && seen.Add(key))
                    asked.Add(key);
            }
            foreach (var (hash, _) in stored)
            {
                if (seen.Add(hash))
                    asked.Add(hash);
            }
            if (asked.Count > 0 && await ask(asked).ConfigureAwait(false) is { } lacking)
                absent = new HashSet<string>(lacking, StringComparer.OrdinalIgnoreCase);
        }
        if (width > 1)
            await packing.StoreAheadAsync(width, ct).ConfigureAwait(false);
        foreach (var uri in locals)
            await packing.UploadAsync(uri).ConfigureAwait(false);
        foreach (var (_, uri) in constants)
            await packing.UploadAsync(uri).ConfigureAwait(false);

        // lost parts go back one at a time. only happens to a save whose parts got cleaned away, and a few big ones
        // read at once would all sit in memory
        var restored = new Dictionary<string, Restore>(StringComparer.Ordinal);
        var stranded = new List<(string Hash, string Uri)>();
        if (absent != null && restore != null)
        {
            foreach (var (hash, uri) in stored)
            {
                if (!absent.Contains(hash))
                    continue;
                var back = await restore(hash).ConfigureAwait(false);
                if (!back.Here)
                    stranded.Add((hash, uri));
                else if (back.Error != null)
                    packing.Problems.Add((uri, $"is missing on the server and did not go up again: {back.Error}"));
                else
                    restored[hash] = back;
            }
        }

        if (packing.Problems.Count > 0 || packing.Missing.Count > 0 || stranded.Count > 0)
        {
            var uses = new Dictionary<string, string>(StringComparer.Ordinal);
            DescribeUses(root, null, null, uses);
            foreach (var (uri, why) in packing.Problems)
                problems?.Add($"{packing.NameOf(uri, uses)} {why}");
            if (packing.Problems.Count > 0)
                return new List<CloudAssetEntry>();
            foreach (var uri in packing.Missing)
                dropped?.Add(packing.NameOf(uri, uses));
            foreach (var (hash, uri) in stranded)
                lost?.Add(earlier.TryGetValue(hash, out var was) && was.Name.Length > 0 && !string.Equals(was.Name, hash, StringComparison.OrdinalIgnoreCase)
                    ? was.Name + was.Extension
                    : packing.NameOf(uri, uses));
        }

        var gone = new HashSet<string>(packing.Missing, StringComparer.Ordinal);
        var byUri = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (uri, hash) in packing.Hashes)
        {
            if (hash != null)
                byUri[uri] = hash;
        }
        foreach (var (entry, uri) in constants)
        {
            if (byUri.TryGetValue(uri, out var hash))
                entry.Children["Json"] = new DataTreeValue(GraphValue.Of($"{CloudScheme}:///{hash}").ToJson());
            else if (gone.Contains(uri))
                entry.Children["Json"] = new DataTreeValue(string.Empty);
        }
        if (gone.Count > 0)
            Clear(root, gone);

        var builtins = new List<string>();
        CollectUrls(root, "res", builtins);
        CollectUrls(root, "lumres", builtins);
        foreach (var uri in builtins)
        {
            if (byUri.ContainsKey(uri))
                continue;
            var hash = Assets.BuiltinAssetRegistry.HashFor(uri);
            if (hash != null)
                byUri[uri] = hash;
        }

        if (byUri.Count > 0)
            Rewrite(root, uri => byUri.TryGetValue(uri, out var hash) ? new Uri($"{CloudScheme}:///{hash}") : null);

        var manifest = new List<CloudAssetEntry>(packing.Manifest);
        var listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in manifest)
            listed.Add(entry.Hash);
        Dictionary<string, LocalAssetRecord>? records = null;
        foreach (var (hash, _) in stored)
        {
            if (!listed.Add(hash))
                continue;
            records ??= packing.Records();
            var entry = Describe(hash, earlier, records, packing.Cache);
            if (restored.TryGetValue(hash, out var back))
            {
                entry.SizeBytes = back.Size;
                if (entry.Extension.Length == 0 && back.Extension.Length > 0)
                {
                    entry.Extension = back.Extension;
                    entry.Type = TypeOf(back.Extension);
                }
                entry.LocalUri = back.LocalUri ?? string.Empty;
            }
            if (entry.Extension.Length == 0 && packing.Peek(hash) is { Length: > 0 } signed)
            {
                entry.Extension = signed;
                entry.Type = TypeOf(signed);
            }
            manifest.Add(entry);
        }

        var list = new DataTreeList();
        foreach (var entry in manifest)
        {
            var node = new DataTreeDictionary();
            node.Add("hash", entry.Hash);
            node.Add("name", entry.Name);
            node.Add("ext", entry.Extension);
            node.Add("type", entry.Type);
            node.Add("size", entry.SizeBytes);
            list.Add(node);
        }
        root.AddOrUpdate(ManifestKey, list);
        return manifest;
    }

    public static List<CloudAssetEntry> ReadManifest(DataTreeDictionary root)
    {
        var manifest = new List<CloudAssetEntry>();
        var list = root.TryGetList(ManifestKey);
        if (list == null)
            return manifest;
        foreach (var node in list)
        {
            if (node is not DataTreeDictionary d)
                continue;
            manifest.Add(new CloudAssetEntry
            {
                Hash = d.ExtractOrDefault("hash", string.Empty),
                Name = d.ExtractOrDefault("name", string.Empty),
                Extension = d.ExtractOrDefault("ext", string.Empty),
                Type = d.ExtractOrDefault("type", "other"),
                SizeBytes = d.ExtractOrDefault("size", 0L),
            });
        }
        return manifest;
    }

    private static async Task<List<(string Hash, string Uri)>> StoredPartsAsync(DataTreeDictionary root, Packing packing,
        IEnumerable<string> listedBefore)
    {
        var addresses = new List<string>();
        CollectUrls(root, CloudScheme, addresses);
        addresses.AddRange(packing.Cloud);
        foreach (var hash in listedBefore)
            addresses.Add($"{CloudScheme}:///{hash}");
        var parts = new List<(string Hash, string Uri)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        // grows during the walk, a stored script read here adds what it names
        for (int i = 0; i < addresses.Count; i++)
        {
            var hash = PartOf(HashOf(addresses[i]));
            if (hash == null || !seen.Add(hash) || Assets.BuiltinAssetRegistry.ResUriFor(hash) != null)
                continue;
            parts.Add((hash, addresses[i]));
            await packing.ReadStoredScriptAsync(hash, addresses[i], addresses).ConfigureAwait(false);
        }
        return parts;
    }

    // preserve a prior part's extension and size, or recover them from the local copy.
    // without a local copy, size stays zero; the store measures uploaded bytes itself - xlinka
    private static CloudAssetEntry Describe(string hash, Dictionary<string, CloudAssetEntry> earlier,
        Dictionary<string, LocalAssetRecord> records, ContentCache? cache)
    {
        if (earlier.TryGetValue(hash, out var was))
            return new CloudAssetEntry { Hash = hash, Name = was.Name, Extension = was.Extension, Type = was.Type, SizeBytes = was.SizeBytes };
        var entry = new CloudAssetEntry { Hash = hash, Name = hash };
        if (records.TryGetValue(hash, out var record) && File.Exists(record.FilePath))
        {
            entry.Extension = KnownExtension(LocalDB.ExtensionOf(record));
            entry.Type = TypeOf(entry.Extension);
            entry.SizeBytes = record.FileSize > 0 ? record.FileSize : 0;
            var original = record.OriginalFileName;
            if (!string.IsNullOrEmpty(original) && !original.StartsWith(hash, StringComparison.OrdinalIgnoreCase))
                entry.Name = Path.GetFileNameWithoutExtension(original);
        }
        else if (cache != null && cache.LengthOf(hash) is var length && length > 0)
        {
            entry.SizeBytes = length;
        }
        return entry;
    }

    // store-style hash of a cloud part, null if it isn't a content hash
    private static string? PartOf(string? hash)
    {
        if (string.IsNullOrEmpty(hash))
            return null;
        var key = hash.ToLowerInvariant();
        return IsContentHash(key) ? key : null;
    }

    private static bool IsCloudAddress(string? text)
        => !string.IsNullOrEmpty(text) && text.StartsWith(CloudScheme + ":", StringComparison.Ordinal) && PartOf(HashOf(text)) != null;

    public static Task<int> PrefetchAsync(DataTreeDictionary root, LumoraClient client, LocalDB db, List<string>? problems = null,
        IProgress<float>? progress = null)
        => PrefetchAsync(root, CloudVariants.SourceFor(client), db, problems, progress);

    public static async Task<int> PrefetchAsync(DataTreeDictionary root, ICloudVariantSource source, LocalDB db, List<string>? problems = null,
        IProgress<float>? progress = null)
    {
        var manifest = ReadManifest(root);
        var extensions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var textures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in manifest)
        {
            extensions[entry.Hash] = entry.Extension;
            if (entry.Type == "texture")
                textures.Add(entry.Hash);
        }

        var cloud = new List<string>();
        CollectUrls(root, CloudScheme, cloud);
        var wanted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var uri in cloud)
        {
            var hash = HashOf(uri);
            if (!string.IsNullOrEmpty(hash))
                wanted.Add(hash);
        }

        int fetched = 0;
        int settled = 0;
        // parts download in parallel, one refusal mustnt stop the rest. failures collect under one lock -xlinka
        var failures = new List<string>();
        await Parallel.ForEachAsync(wanted, new ParallelOptions { MaxDegreeOfParallelism = Engine.UseConstrainedResources ? 2 : UploadWidth }, async (hash, _) =>
        {
            try
            {
                if (db.Exists($"local://cloud/{hash}"))
                    return;
                if (textures.Contains(hash) && await CloudVariants.PrefetchAsync(db, hash, source).ConfigureAwait(false))
                {
                    Interlocked.Increment(ref fetched);
                    return;
                }
                var (data, error) = await source.FetchAsync(hash).ConfigureAwait(false);
                if (data == null)
                {
                    lock (failures) failures.Add($"could not fetch {hash}: {error ?? "no answer"}");
                    return;
                }
                // listed with no extension it goes by its signature. filed as .bin a mesh never decodes and a held
                // part is never fetched twice, so that record would stick for good
                var ext = extensions.TryGetValue(hash, out var known) && !string.IsNullOrEmpty(known) ? known
                    : SignedAs(data) is { Length: > 0 } signed ? signed : UnknownExtension;
                if (await db.SaveAssetAsync(data, ext, received: true).ConfigureAwait(false) != null)
                    Interlocked.Increment(ref fetched);
                else
                    lock (failures) failures.Add($"could not store {hash}");
            }
            catch (Exception ex)
            {
                lock (failures) failures.Add($"could not fetch {hash}: {ex.Message}");
            }
            finally
            {
                progress?.Report((float)Interlocked.Increment(ref settled) / wanted.Count);
            }
        }).ConfigureAwait(false);
        problems?.AddRange(failures);
        return fetched;
    }

    // hash from a lumora:///<hash> URL, null for anything else
    public static string? HashOf(string uri)
    {
        if (string.IsNullOrEmpty(uri) || !uri.StartsWith(CloudScheme + ":", StringComparison.Ordinal))
            return null;
        var trimmed = uri.Substring(CloudScheme.Length + 1).Trim('/');
        int slash = trimmed.IndexOf('/');
        if (slash >= 0)
            trimmed = trimmed.Substring(slash + 1);
        int query = trimmed.IndexOf('?');
        if (query >= 0)
            trimmed = trimmed.Substring(0, query);
        // an extension after the hash is the same blob
        int dot = trimmed.IndexOf('.');
        if (dot >= 0)
            trimmed = trimmed.Substring(0, dot);
        return trimmed.Length == 0 ? null : trimmed;
    }

    private static bool IsContentHash(string key)
    {
        if (key.Length != 64)
            return false;
        foreach (var c in key)
        {
            if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')))
                return false;
        }
        return true;
    }

    public static string TypeOf(string extension)
    {
        switch (extension.ToLowerInvariant())
        {
            case ".png":
            case ".jpg":
            case ".jpeg":
            case ".webp":
            case ".tga":
            case ".bmp":
            case ".ktx":
            case ".ktx2":
            case ".dds":
            case ".exr":
            case ".hdr":
            case ".tif":
            case ".tiff":
                return "texture";
            case ".lmesh":
            case ".obj":
            case ".fbx":
            case ".glb":
            case ".gltf":
                return "mesh";
            case ".wav":
            case ".mp3":
            case ".ogg":
            case ".flac":
            case ".m4a":
            case ".aac":
            case ".opus":
            case ".aiff":
                return "audio";
            case ".lanm":
                return "animation";
            case ".lumshader":
            case ".gdshader":
                return "shader";
            default:
                return "other";
        }
    }

    // keep every local file the tree names, any source, a world saved here has to open with the senders gone
    public static void KeepLocalFiles(DataTreeNode root, LocalDB? db)
    {
        if (db == null)
            return;
        var locals = new List<string>();
        CollectUrls(root, "local", locals);
        foreach (var uri in locals)
            db.Keep(uri);
    }

    // points the parts localOf knows at this machine's own copies, an opened package's files live nowhere else
    internal static void Rehome(DataTreeDictionary root, Func<string, string?> localOf)
    {
        Rewrite(root, uri => IsCloudAddress(uri) && localOf(PartOf(HashOf(uri))!) is { } local ? new Uri(local) : null);
        var entries = new List<(DataTreeDictionary Entry, string? Node)>();
        CollectNodeValues(root, null, entries);
        foreach (var (entry, _) in entries)
        {
            if (entry.TryGetNode("Json") is not DataTreeValue { IsUrl: false, Value: string } json)
                continue;
            try
            {
                var value = GraphValue.ParseJson(json.Extract<string>());
                if (value.Kind == GraphValueKind.String && IsCloudAddress(value.String) && localOf(PartOf(HashOf(value.String!))!) is { } local)
                    entry.Children["Json"] = new DataTreeValue(GraphValue.Of(local).ToJson());
            }
            catch (GraphFormatException)
            {
            }
        }
    }

    // same for a stored script. null = nothing in it moved
    internal static async Task<byte[]?> RehomeScriptAsync(byte[] script, Func<string, Task<string?>> localOf)
    {
        ScriptGraph graph;
        try
        {
            graph = ScriptGraph.Parse(script);
        }
        catch (GraphFormatException)
        {
            return null;
        }
        bool moved = false;
        foreach (var node in graph.Nodes)
        {
            foreach (var port in new List<string>(node.Values.Keys))
            {
                var value = node.Values[port];
                if (value.Kind != GraphValueKind.String || !IsCloudAddress(value.String)
                    || await localOf(PartOf(HashOf(value.String!))!).ConfigureAwait(false) is not { } local)
                    continue;
                node.Values[port] = GraphValue.Of(local);
                moved = true;
            }
        }
        return moved ? graph.ToUtf8Json() : null;
    }

    // TREE WALKS

    // fetch local files the tree names that this machine lacks from the session first. a raw file stays on its
    // importers machine till requested and a save packed without it would clear its address
    public static async Task GatherAbsentAsync(DataTreeDictionary root, LocalDB db)
    {
        var locals = new List<string>();
        CollectUrls(root, "local", locals);
        var waits = new List<Task>();
        foreach (var uri in new HashSet<string>(locals, StringComparer.Ordinal))
        {
            if (!db.Exists(uri))
                waits.Add(Networking.AssetFetcher.EnsureLocalAsync(uri));
        }
        if (waits.Count > 0)
            await Task.WhenAll(waits).ConfigureAwait(false);
    }

    private static void CollectUrls(DataTreeNode node, string scheme, List<string> into)
    {
        switch (node)
        {
            case DataTreeDictionary d:
                foreach (var child in d.Children.Values)
                    CollectUrls(child, scheme, into);
                break;
            case DataTreeList l:
                foreach (var child in l.Children)
                    CollectUrls(child, scheme, into);
                break;
            case DataTreeValue v when v.IsUrl:
                {
                    var text = ((string)v.Value!).Substring(1);
                    if (text.StartsWith(scheme + ":", StringComparison.Ordinal))
                        into.Add(text);
                    break;
                }
        }
    }

    // clears every URL value naming one of these, saved like an empty reference. value nodes are immutable, so a
    // rewritten URL is a new node in the old one's place
    private static void Clear(DataTreeNode node, HashSet<string> gone)
    {
        switch (node)
        {
            case DataTreeDictionary d:
                foreach (var key in new List<string>(d.Children.Keys))
                {
                    if (d.Children[key] is DataTreeValue { IsUrl: true } v && gone.Contains(((string)v.Value!).Substring(1)))
                        d.Children[key] = new DataTreeValue((Uri?)null);
                    else
                        Clear(d.Children[key], gone);
                }
                break;
            case DataTreeList l:
                for (int i = 0; i < l.Children.Count; i++)
                {
                    if (l.Children[i] is DataTreeValue { IsUrl: true } v && gone.Contains(((string)v.Value!).Substring(1)))
                        l.Children[i] = new DataTreeValue((Uri?)null);
                    else
                        Clear(l.Children[i], gone);
                }
                break;
        }
    }

    private static void Rewrite(DataTreeNode node, Func<string, Uri?> map)
    {
        switch (node)
        {
            case DataTreeDictionary d:
                {
                    var keys = new List<string>(d.Children.Keys);
                    foreach (var key in keys)
                    {
                        var child = d.Children[key];
                        if (child is DataTreeValue v && v.IsUrl)
                        {
                            var replacement = map(((string)v.Value!).Substring(1));
                            if (replacement != null)
                                d.Children[key] = new DataTreeValue(replacement);
                        }
                        else
                        {
                            Rewrite(child, map);
                        }
                    }
                    break;
                }
            case DataTreeList l:
                {
                    for (int i = 0; i < l.Children.Count; i++)
                    {
                        var child = l.Children[i];
                        if (child is DataTreeValue v && v.IsUrl)
                        {
                            var replacement = map(((string)v.Value!).Substring(1));
                            if (replacement != null)
                                l.Children[i] = new DataTreeValue(replacement);
                        }
                        else
                        {
                            Rewrite(child, map);
                        }
                    }
                    break;
                }
        }
    }

    private static readonly string NodeTypeName = typeof(Components.Scripting.ScriptGraphNode).FullName!;

    private static void CollectNodeValues(DataTreeNode node, string? slot, List<(DataTreeDictionary Entry, string? Node)> into)
    {
        switch (node)
        {
            case DataTreeDictionary d:
                if (d.ContainsKey("Components") && d.TryGetNode("Name") is DataTreeValue { IsUrl: false, Value: string } name)
                    slot = name.Extract<string>();
                if (d.TryGetNode("Type") is DataTreeValue { Value: string type } && type == NodeTypeName
                    && d.TryGetDictionary("Data")?.TryGetList("Values") is { } values)
                {
                    foreach (var value in values.Children)
                    {
                        if (value is DataTreeDictionary entry)
                            into.Add((entry, slot));
                    }
                    break;
                }
                foreach (var child in d.Children.Values)
                    CollectNodeValues(child, slot, into);
                break;
            case DataTreeList l:
                foreach (var child in l.Children)
                    CollectNodeValues(child, slot, into);
                break;
        }
    }

    private static void DescribeUses(DataTreeNode node, string? slot, string? component, Dictionary<string, string> uses)
    {
        switch (node)
        {
            case DataTreeDictionary d:
                if (d.ContainsKey("Components") && d.TryGetNode("Name") is DataTreeValue { IsUrl: false, Value: string } name)
                    slot = name.Extract<string>();
                if (d.ContainsKey("Data") && d.TryGetNode("Type") is DataTreeValue { Value: string type })
                    component = ShortTypeName(type);
                foreach (var child in d.Children.Values)
                    DescribeUses(child, slot, component, uses);
                break;
            case DataTreeList l:
                foreach (var child in l.Children)
                    DescribeUses(child, slot, component, uses);
                break;
            case DataTreeValue v when v.IsUrl:
                uses.TryAdd(((string)v.Value!).Substring(1), slot != null ? $"\"{slot}\" ({component})" : $"its {component ?? "asset"}");
                break;
        }
    }

    private static string ShortTypeName(string type)
    {
        int generic = type.IndexOfAny(new[] { '`', '[' });
        if (generic > 0)
            type = type.Substring(0, generic);
        return type.Substring(type.LastIndexOf('.') + 1);
    }

    // whole value is a local asset address, local://<machine>/<record>. text that only mentions one isn't a URL value and stays
    private static bool IsLocalAddress(string? text)
    {
        if (string.IsNullOrEmpty(text) || !text.StartsWith("local://", StringComparison.Ordinal))
            return false;
        var rest = text.AsSpan(8);
        int slash = rest.IndexOf('/');
        if (slash <= 0 || slash == rest.Length - 1 || rest.Slice(slash + 1).IndexOf('/') >= 0)
            return false;
        foreach (char c in rest)
        {
            if (c != '/' && c != '-' && c != '_' && c != '.' && c != '~' && !char.IsAsciiLetterOrDigit(c))
                return false;
        }
        return true;
    }

    // deduplicate uploads by resulting content hash within one save - xlinka
    private sealed class Packing
    {
        // (local address, path on disk) -> (uploaded hash, size) or (no hash, error)
        private readonly Func<string, string, Task<(string? Hash, long Size, string? Error)>> _store;
        private readonly LocalDB? _db;
        private readonly Dictionary<string, string?> _files = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _sources = new(StringComparer.Ordinal);
        private readonly Dictionary<string, ScriptGraph> _graphs = new(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _namedIn = new(StringComparer.Ordinal);
        private readonly Dictionary<string, (string? Hash, long Size, string? Error)> _ahead = new(StringComparer.Ordinal);

        public readonly Dictionary<string, string?> Hashes = new(StringComparer.Ordinal);
        public readonly List<CloudAssetEntry> Manifest = new();
        public readonly List<(string Uri, string Why)> Problems = new();

        public readonly List<string> Missing = new();
        public readonly List<string> Found = new();

        // cloud addresses typed into script nodes, open or stored, parts from an earlier save
        public readonly List<string> Cloud = new();

        // download cache, a part fetched for a load and never filed may still be in it
        public ContentCache? Cache { get; init; }
        public bool CompactTextures { get; init; }
        public CancellationToken Token { get; init; }

        public string SourceOf(string uri) => _sources.TryGetValue(uri, out var source) ? source : uri;

        public Packing(Func<string, string, Task<(string? Hash, long Size, string? Error)>> store, LocalDB? db)
        {
            _store = store;
            _db = db;
        }

        public void NameIn(string uri, string where) => _namedIn.TryAdd(uri, where);

        // local asset records by hash, read once
        public Dictionary<string, LocalAssetRecord> Records()
        {
            var records = new Dictionary<string, LocalAssetRecord>(StringComparer.OrdinalIgnoreCase);
            if (_db == null)
                return records;
            foreach (var record in _db.GetAllRecords())
            {
                if (!string.IsNullOrEmpty(record.Hash))
                    records.TryAdd(record.Hash, record);
            }
            return records;
        }

        // what the copy held here opens with, for a part listed with no extension. the first bytes only, never the file
        public string Peek(string hash)
        {
            if (_db?.UriForHash(hash) is not { } uri)
                return string.Empty;
            try
            {
                using var stream = _db.OpenRead(uri);
                if (stream == null)
                    return string.Empty;
                Span<byte> head = stackalloc byte[32];
                int read = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
                return SignedAs(head[..read]);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
                or System.Security.Cryptography.CryptographicException)
            {
                return string.Empty;
            }
        }

        // a stored script found by cloud address if this machine has it, the cloud addresses on its nodes are parts
        // of the save too
        public async Task ReadStoredScriptAsync(string hash, string address, List<string> into)
        {
            if (_db?.UriForHash(hash) is not { } uri
                || !string.Equals(_db.GetExtension(uri), ScriptGraphAsset.Extension, StringComparison.OrdinalIgnoreCase))
                return;
            var bytes = await _db.ReadAssetBytesAsync(uri).ConfigureAwait(false);
            if (bytes == null)
                return;
            ScriptGraph graph;
            try
            {
                graph = ScriptGraph.Parse(bytes);
            }
            catch (GraphFormatException)
            {
                return;
            }
            foreach (var node in graph.Nodes)
            {
                foreach (var value in node.Values.Values)
                {
                    if (value.Kind == GraphValueKind.String && IsCloudAddress(value.String))
                    {
                        into.Add(value.String!);
                        NameIn(value.String!, address);
                    }
                }
            }
        }

        // disk size of the local files found, each counted once
        public long FoundBytes()
        {
            long total = 0;
            var counted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var path in _files.Values)
            {
                if (path == null || !counted.Add(path))
                    continue;
                try
                {
                    total += new FileInfo(path).Length;
                }
                catch (IOException)
                {
                }
            }
            return total;
        }

        // finds the file behind a URL, plus every URL constant of a stored script graph it names
        public async Task FindAsync(string uri)
        {
            if (_files.ContainsKey(uri))
                return;
            var path = _db?.GetFilePath(uri);
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                _files[uri] = null;
                Missing.Add(uri);
                return;
            }
            if (CompactTextures && _db != null)
            {
                var source = await TextureStorage.ForTransferAsync(_db, uri, Token).ConfigureAwait(false);
                if (source != uri)
                {
                    _sources[uri] = source;
                    path = _db.GetFilePath(source);
                    _db.Keep(source);
                }
            }
            _files[uri] = path;
            Found.Add(uri);
            // a save names it, keep it on this machine whatever brought it here
            _db?.Keep(uri);
            if (!string.Equals(_db!.GetExtension(SourceOf(uri)), ScriptGraphAsset.Extension, StringComparison.OrdinalIgnoreCase))
                return;

            var bytes = await _db!.ReadAssetBytesAsync(uri).ConfigureAwait(false);
            if (bytes == null)
                return;
            ScriptGraph graph;
            try
            {
                graph = ScriptGraph.Parse(bytes);
            }
            catch (GraphFormatException)
            {
                return;
            }
            var named = new List<string>();
            foreach (var node in graph.Nodes)
            {
                foreach (var value in node.Values.Values)
                {
                    if (value.Kind != GraphValueKind.String)
                        continue;
                    if (IsLocalAddress(value.String))
                        named.Add(value.String!);
                    else if (IsCloudAddress(value.String))
                    {
                        Cloud.Add(value.String!);
                        NameIn(value.String!, uri);
                    }
                }
            }
            if (named.Count == 0)
                return;
            _graphs[uri] = graph;
            foreach (var inner in named)
            {
                NameIn(inner, uri);
                await FindAsync(inner).ConfigureAwait(false);
            }
        }

        // uploads the save's plain files ahead, several at once. a stored script naming its own files waits until
        // those are up, same for anything over the size limit
        public async Task StoreAheadAsync(int width, CancellationToken ct)
        {
            var plain = new List<(string Uri, string Path)>();
            foreach (var uri in Found)
            {
                if (_graphs.ContainsKey(uri) || !_files.TryGetValue(uri, out var path) || path == null)
                    continue;
                try
                {
                    if (new FileInfo(path).Length <= AheadLimit)
                        plain.Add((uri, path));
                }
                catch (IOException)
                {
                }
            }
            if (plain.Count < 2)
                return;
            var stored = new (string? Hash, long Size, string? Error)[plain.Count];
            var options = new ParallelOptions { MaxDegreeOfParallelism = width, CancellationToken = ct };
            await Parallel.ForEachAsync(System.Linq.Enumerable.Range(0, plain.Count), options,
                async (i, _) => stored[i] = await _store(SourceOf(plain[i].Uri), plain[i].Path).ConfigureAwait(false)).ConfigureAwait(false);
            for (int i = 0; i < plain.Count; i++)
                _ahead[plain[i].Uri] = stored[i];
        }

        public async Task<string?> UploadAsync(string uri)
        {
            if (Hashes.TryGetValue(uri, out var known))
                return known;
            Hashes[uri] = null;
            if (!_files.TryGetValue(uri, out var path) || path == null)
                return null;

            var source = SourceOf(uri);
            if (_graphs.TryGetValue(uri, out var graph))
            {
                foreach (var node in graph.Nodes)
                {
                    foreach (var port in new List<string>(node.Values.Keys))
                    {
                        var value = node.Values[port];
                        if (value.Kind != GraphValueKind.String || !IsLocalAddress(value.String))
                            continue;
                        if (Missing.Contains(value.String!))
                        {
                            node.Values.Remove(port);
                            continue;
                        }
                        if (value.String == uri || await UploadAsync(value.String!).ConfigureAwait(false) is not { } inner)
                        {
                            Problems.Add((uri, "names a file that did not go up"));
                            return null;
                        }
                        node.Values[port] = GraphValue.Of($"{CloudScheme}:///{inner}");
                    }
                }
                var restored = await _db!.SaveAssetAsync(graph.ToUtf8Json(), ScriptGraphAsset.Extension).ConfigureAwait(false);
                path = restored == null ? null : _db.GetFilePath(restored);
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                {
                    Problems.Add((uri, "could not be stored again"));
                    return null;
                }
                source = restored!;
            }

            var (stored, size, error) = !_graphs.ContainsKey(uri) && _ahead.TryGetValue(uri, out var ahead)
                ? ahead
                : await _store(source, path).ConfigureAwait(false);
            if (stored == null)
            {
                Problems.Add((uri, $"did not upload: {error ?? "no answer"}"));
                return null;
            }
            Hashes[uri] = stored;
            // extension from the record, not the file, a sealed file's name is a random id with no extension
            var extension = _db?.GetExtension(source) ?? Path.GetExtension(path) ?? string.Empty;
            Manifest.Add(new CloudAssetEntry
            {
                Hash = stored,
                Name = _db?.GetStoredName(source) ?? Path.GetFileNameWithoutExtension(path) ?? stored,
                Extension = extension,
                Type = TypeOf(extension),
                SizeBytes = size,
                LocalUri = source,
            });
            return stored;
        }

        public string NameOf(string uri, Dictionary<string, string> uses, int depth = 0)
        {
            if (FileName(uri) is { } file)
                return file;
            if (uses.TryGetValue(uri, out var place))
                return $"the file on {place}";
            if (_namedIn.TryGetValue(uri, out var namer) && depth < 8)
            {
                if (!IsLocalAddress(namer) && !IsCloudAddress(namer))
                    return namer;
                return $"a file named in the script on {(uses.TryGetValue(namer, out var script) ? script : NameOf(namer, uses, depth + 1))}";
            }
            return uri;
        }

        private string? FileName(string uri)
        {
            if (_db == null || !uri.StartsWith("local://", StringComparison.Ordinal))
                return null;
            var key = uri.Substring(uri.IndexOf('/', 8) + 1);
            foreach (var record in _db.GetAllRecords())
            {
                if (record.Hash == key && !string.IsNullOrEmpty(record.OriginalFileName)
                    && !record.OriginalFileName.StartsWith(record.Hash, StringComparison.OrdinalIgnoreCase))
                    return record.OriginalFileName;
            }
            return null;
        }
    }
}
