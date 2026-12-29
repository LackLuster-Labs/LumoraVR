// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Formats.Tar;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading;
using Lumora.Core.Logging;

namespace Lumora.Core.Assets.Interop.Unity;

public sealed class UnityPackageAsset
{
    public string Guid = "";
    // as the package states it, "Assets/Folder/File.ext", forward slashes
    public string Path = "";
    // extracted file path, null for a folder entry
    public string? File;
    public long Size;
    public string? Meta;

    public string Extension => System.IO.Path.GetExtension(Path).ToLowerInvariant();
    public string Name => System.IO.Path.GetFileNameWithoutExtension(Path);
}

// gzipped tar, one GUID folder per asset, "asset" (bytes), "asset.meta" (YAML), "pathname" (project path)
// untrusted so paths get rebuilt from cleaned segments, must land in the extraction folder, size and entries capped -xlinka
public sealed class UnityPackageArchive : IDisposable
{
    public const long MaxTotalBytes = 6L * 1024 * 1024 * 1024;
    public const int MaxEntries = 200_000;

    public readonly string SourcePath;
    public readonly string Root;
    public readonly Dictionary<string, UnityPackageAsset> ByGuid = new(StringComparer.OrdinalIgnoreCase);
    public readonly Dictionary<string, UnityPackageAsset> ByPath = new(StringComparer.OrdinalIgnoreCase);
    public long TotalBytes { get; private set; }

    private bool _disposed;

    private UnityPackageArchive(string sourcePath, string root)
    {
        SourcePath = sourcePath;
        Root = root;
    }

    public string Name => System.IO.Path.GetFileNameWithoutExtension(SourcePath);

    public static UnityPackageArchive Extract(string packagePath, string tempRoot, CancellationToken cancel = default)
    {
        string root = System.IO.Path.Combine(tempRoot, "unitypackage-" + System.Guid.NewGuid().ToString("N")[..12]);
        Directory.CreateDirectory(root);
        var archive = new UnityPackageArchive(packagePath, System.IO.Path.GetFullPath(root));
        try
        {
            archive.ReadAll(cancel);
            return archive;
        }
        catch
        {
            archive.Dispose();
            throw;
        }
    }

    private void ReadAll(CancellationToken cancel)
    {
        string staging = System.IO.Path.Combine(Root, ".staging");
        Directory.CreateDirectory(staging);
        var pathnames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var metas = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var staged = new Dictionary<string, (string File, long Size)>(StringComparer.OrdinalIgnoreCase);
        int entries = 0;

        using (var file = System.IO.File.OpenRead(SourcePath))
        using (var gzip = new GZipStream(file, CompressionMode.Decompress))
        using (var tar = new TarReader(gzip))
        {
            TarEntry? entry;
            while ((entry = tar.GetNextEntry()) != null)
            {
                cancel.ThrowIfCancellationRequested();
                if (++entries > MaxEntries)
                    throw new InvalidDataException($"The package has more than {MaxEntries} entries.");
                if (entry.EntryType is not (TarEntryType.RegularFile or TarEntryType.V7RegularFile) || entry.DataStream == null)
                    continue;
                var parts = entry.Name.Replace('\\', '/').TrimStart('.', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length != 2 || !IsGuid(parts[0]))
                    continue;
                string guid = parts[0].ToLowerInvariant();
                switch (parts[1])
                {
                    case "pathname":
                        pathnames[guid] = ReadSmallText(entry.DataStream, 4096);
                        break;
                    case "asset.meta":
                        metas[guid] = ReadSmallText(entry.DataStream, 4 * 1024 * 1024);
                        break;
                    case "asset":
                        {
                            long size = entry.Length;
                            if (TotalBytes + size > MaxTotalBytes)
                                throw new InvalidDataException("The package unpacks to more than the import limit.");
                            string target = System.IO.Path.Combine(staging, guid);
                            using (var output = System.IO.File.Create(target))
                                entry.DataStream.CopyTo(output);
                            TotalBytes += size;
                            staged[guid] = (target, size);
                            break;
                        }
                }
            }
        }

        foreach (var (guid, raw) in pathnames)
        {
            var path = CleanPath(raw);
            if (path == null)
            {
                Logger.Warn($"UnityPackage: skipped an entry with an unusable path '{raw}'.");
                continue;
            }
            var asset = new UnityPackageAsset { Guid = guid, Path = path };
            metas.TryGetValue(guid, out asset.Meta);
            if (staged.TryGetValue(guid, out var data))
            {
                string destination = System.IO.Path.GetFullPath(System.IO.Path.Combine(Root, path.Replace('/', System.IO.Path.DirectorySeparatorChar)));
                if (!destination.StartsWith(Root + System.IO.Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                {
                    Logger.Warn($"UnityPackage: skipped '{path}', it resolves outside the package.");
                    continue;
                }
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(destination)!);
                if (System.IO.File.Exists(destination))
                    destination = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(destination)!,
                        System.IO.Path.GetFileNameWithoutExtension(destination) + "_" + guid[..6] + System.IO.Path.GetExtension(destination));
                System.IO.File.Move(data.File, destination);
                asset.File = destination;
                asset.Size = data.Size;
            }
            ByGuid[guid] = asset;
            ByPath.TryAdd(path, asset);
        }
        try { Directory.Delete(staging, true); } catch { }
    }

    // takes a bare guid or a "guid:fileID" key, the file either way
    public UnityPackageAsset? Find(string? key)
        => key != null && ByGuid.TryGetValue(key.Contains(':') ? UnityRef.GuidOf(key) : key, out var asset) ? asset : null;

    public string? ReadText(UnityPackageAsset? asset)
    {
        if (asset?.File == null || !System.IO.File.Exists(asset.File))
            return null;
        return System.IO.File.ReadAllText(asset.File, Encoding.UTF8);
    }

    private static readonly HashSet<string> SavedAssetExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".asset", ".mat", ".controller", ".overridecontroller", ".anim", ".mask",
    };

    // a file the package format saves objects into, as text or binary, rather than one an importer reads
    internal static bool IsSavedAsset(UnityPackageAsset asset) => SavedAssetExtensions.Contains(asset.Extension);

    private readonly Dictionary<string, UnityAssetIndex?> _indexes = new(StringComparer.OrdinalIgnoreCase);
    private readonly SortedSet<string> _binary = new(StringComparer.OrdinalIgnoreCase);

    // saved asset files asked for that are in binary form with no field layouts saved, so nothing inside them came across
    public IReadOnlyList<string> BinaryAssets
    {
        get
        {
            lock (_binary)
                return _binary.ToList();
        }
    }

    // the text holding the object a key names, null when it isn't text
    public string? ObjectText(string? key)
        => Find(key) is { } asset ? ObjectText(asset, key!.Contains(':') ? UnityRef.FileIdOf(key) : 0) : null;

    public string? ObjectText(UnityPackageAsset asset, long fileId)
    {
        if (asset.File == null || !System.IO.File.Exists(asset.File))
            return null;
        var index = Index(asset);
        if (index == null)
            return null;
        if (!index.CanRead)
        {
            NoteBinary(asset);
            return null;
        }
        try
        {
            string key = asset.Guid + ":" + fileId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            bool whole;
            lock (_selfContained)
                whole = _selfContained.Contains(key);
            if (!whole && IsSavedAsset(asset) && IsControllerRoot(index, fileId) && index.Read(asset.File, asset.Guid, fileId, orphans: false) is { } own)
            {
                if (WithPartsInOtherFiles(own, asset.Guid) is { } joined)
                    return joined;
                lock (_selfContained)
                    _selfContained.Add(key);
            }
            var text = index.Read(asset.File, asset.Guid, fileId);
            if (text == null && index.Binary)
                NoteBinary(asset);
            return text;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logger.Warn($"UnityPackage: could not read {asset.Path}: {ex.Message}");
            return null;
        }
    }

    private static bool IsControllerRoot(UnityAssetIndex index, long fileId)
        => fileId != 0 ? index.ById.TryGetValue(fileId, out int at) && index.Objects[at].ClassId == 91
            : index.Objects.Exists(o => o.ClassId == 91 && o.FileId == 91 * 100000L);

    private const int MaxJoinedParts = 200_000;

    // controllers that own nothing in another file, read the old way from then on - xlinka
    private readonly HashSet<string> _selfContained = new(StringComparer.OrdinalIgnoreCase);

    // a bake spreads one controller's machines, states and transitions over several files, they join so it reads whole - xlinka
    private string? WithPartsInOtherFiles(string text, string guid)
    {
        var docs = UnityYaml.Parse(text);
        var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var ids = new Dictionary<long, string>();
        foreach (var doc in docs)
        {
            present.Add(guid + ":" + doc.FileId.ToString(System.Globalization.CultureInfo.InvariantCulture));
            ids.TryAdd(doc.FileId, guid);
        }
        var queue = new Queue<(UnityDocument Doc, string Guid)>(docs.Select(d => (d, guid)));
        var joined = new StringBuilder();
        int count = 0;
        while (queue.TryDequeue(out var item) && count < MaxJoinedParts)
        {
            if (item.Doc.ClassId is not (91 or 1107 or 1102 or 1101 or 1109))
                continue;
            foreach (var (fileGuid, fileId) in Pointers(item.Doc.Body, item.Guid, 0))
            {
                string key = fileGuid + ":" + fileId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                if (present.Contains(key))
                    continue;
                int kind = ClassOf(key);
                // trees in other files already come in as motions - xlinka
                if (kind is 0 or 206 || !UnityAssetIndex.Owns(item.Doc.ClassId, kind)
                    || Find(fileGuid) is not { File: not null } other || Index(other) is not { CanRead: true } otherIndex
                    || otherIndex.Read(other.File, other.Guid, fileId, orphans: false) is not { } part)
                    continue;
                foreach (var doc in UnityYaml.Parse(part))
                {
                    string at = fileGuid + ":" + doc.FileId.ToString(System.Globalization.CultureInfo.InvariantCulture);
                    // one object per number in the text, a clash between files would wire one in place of the other - xlinka
                    if (!present.Add(at) || !ids.TryAdd(doc.FileId, fileGuid))
                        continue;
                    joined.Append(UnityYamlWriter.Write(doc, _ => null));
                    queue.Enqueue((doc, fileGuid));
                    count++;
                }
            }
        }
        if (count == 0)
            return null;
        Logger.Debug($"UnityPackage: {count} animator parts joined from other asset files");
        return (text.EndsWith('\n') ? text : text + "\n") + joined;
    }

    // every object pointer in a parsed object, no file named means the object's own - xlinka
    private static IEnumerable<(string Guid, long FileId)> Pointers(UnityNode node, string own, int depth)
    {
        if (depth > 64)
            yield break;
        if (node is UnityMap map)
        {
            if (UnityYamlWriter.IsRef(map))
            {
                long id = map["fileID"]?.Long() ?? 0;
                if (id != 0)
                    yield return (map["guid"]?.Text is { Length: > 0 } g ? g : own, id);
                yield break;
            }
            foreach (var entry in map.Entries)
                foreach (var found in Pointers(entry.Value, own, depth + 1))
                    yield return found;
        }
        else if (node is UnitySeq seq)
        {
            foreach (var item in seq.Items)
                foreach (var found in Pointers(item, own, depth + 1))
                    yield return found;
        }
    }

    // one object a key names as nodes, a binary one straight from its stored bytes, else the main or first of the class
    internal UnityDocument? ObjectDocument(string? key, int classId)
    {
        if (Find(key) is not { File: not null } asset || !System.IO.File.Exists(asset.File) || Index(asset) is not { } index)
            return null;
        long fileId = key!.Contains(':') ? UnityRef.FileIdOf(key) : 0;
        if (index.Binary)
        {
            var doc = index.CanRead ? index.Document(asset.File, fileId, classId) : null;
            if (doc == null)
                NoteBinary(asset);
            return doc;
        }
        UnityDocument? found = null;
        foreach (var doc in UnityYaml.Parse(ObjectText(asset, fileId) ?? ""))
        {
            if (fileId != 0 ? doc.FileId == fileId : (classId == 0 || doc.ClassId == classId) && (found == null || doc.FileId == doc.ClassId * 100000L))
                found = doc;
        }
        return found;
    }

    // the class of the object a key names, 0 when unknown
    internal int ClassOf(string? key)
    {
        if (Find(key) is not { File: not null } asset || !SavedAssetExtensions.Contains(asset.Extension) || Index(asset) is not { CanRead: true } index)
            return 0;
        long fileId = key!.Contains(':') ? UnityRef.FileIdOf(key) : 0;
        if (fileId != 0)
            return index.ById.TryGetValue(fileId, out int at) ? index.Objects[at].ClassId : 0;
        foreach (var entry in index.Objects)
            if (entry.FileId == entry.ClassId * 100000L)
                return entry.ClassId;
        return index.Objects.Count == 1 ? index.Objects[0].ClassId : 0;
    }

    private void NoteBinary(UnityPackageAsset asset)
    {
        if (SavedAssetExtensions.Contains(asset.Extension) && asset.Size >= 20)
            lock (_binary)
                _binary.Add(asset.Path);
    }

    // how many objects of a class a saved asset file holds, 0 for a binary one with no field layouts saved
    public int ObjectCount(UnityPackageAsset asset, int classId)
        => asset.File != null && Index(asset) is { CanRead: true } index ? index.Count(classId) : 0;

    internal UnityAssetIndex? Index(UnityPackageAsset asset)
    {
        lock (_indexes)
        {
            if (_indexes.TryGetValue(asset.Guid, out var known))
                return known;
        }
        UnityAssetIndex? index;
        try
        {
            index = UnityAssetIndex.Build(asset.File!);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Logger.Warn($"UnityPackage: could not index {asset.Path}: {ex.Message}");
            index = null;
        }
        lock (_indexes)
            _indexes[asset.Guid] = index;
        return index;
    }

    public IEnumerable<UnityPackageAsset> OfExtension(string extension)
    {
        foreach (var asset in ByGuid.Values)
            if (asset.File != null && asset.Extension == extension)
                yield return asset;
    }

    private static bool IsGuid(string s)
    {
        if (s.Length != 32)
            return false;
        foreach (char c in s)
            if (!Uri.IsHexDigit(c))
                return false;
        return true;
    }

    private static string ReadSmallText(Stream stream, int limit)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[8192];
        int read;
        while ((read = stream.Read(chunk, 0, chunk.Length)) > 0)
        {
            if (buffer.Length + read > limit)
                throw new InvalidDataException("A package text entry is larger than any real one.");
            buffer.Write(chunk, 0, read);
        }
        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    // first line only since some writers append a second, ffs, forward slashes, no empty, "." or ".." segments, no
    // chars a
    // file name cant hold, no drive or root
    private static string? CleanPath(string raw)
    {
        int newline = raw.IndexOfAny(new[] { '\n', '\r' });
        var line = (newline >= 0 ? raw[..newline] : raw).Trim().Replace('\\', '/');
        if (line.Length == 0 || line.Contains(':'))
            return null;
        var invalid = System.IO.Path.GetInvalidFileNameChars();
        var segments = line.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var cleaned = new List<string>(segments.Length);
        foreach (var segment in segments)
        {
            var s = segment.Trim();
            if (s.Length == 0 || s == "." || s == "..")
                return null;
            var sb = new StringBuilder(s.Length);
            foreach (char c in s)
                sb.Append(Array.IndexOf(invalid, c) >= 0 ? '_' : c);
            var part = sb.ToString().TrimEnd('.', ' ');
            if (part.Length == 0)
                return null;
            cleaned.Add(part.Length > 120 ? part[..120] : part);
        }
        return cleaned.Count == 0 ? null : string.Join('/', cleaned);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        try
        {
            if (Directory.Exists(Root))
                Directory.Delete(Root, true);
        }
        catch (Exception ex)
        {
            Logger.Warn($"UnityPackage: could not remove the extraction folder {Root}: {ex.Message}");
        }
    }
}
