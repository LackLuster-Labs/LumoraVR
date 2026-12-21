// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Lumora.Core.Assets.Interop.Unity;

// byte span of every object in a saved asset file, so one object and what it owns reads without the rest - xlinka
internal sealed class UnityAssetIndex
{
    public readonly record struct Entry(int ClassId, long FileId, long Start, long End);

    private const int MaxObjectBytes = 1024 * 1024 * 1024;
    private static readonly byte[] Marker = "\n--- !u!"u8.ToArray();
    private static readonly Regex AnyFileId = new(@"fileID:\s*'?(-?\d+)", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    public bool Binary;
    // binary with its field layouts saved, its objects come out as the text form would have them
    public bool Readable;
    public long HeaderBytes;
    public readonly List<Entry> Objects = new();
    public readonly Dictionary<long, int> ById = new();
    private WeakReference<UnitySerializedFile>? _serialized;

    public bool CanRead => !Binary || Readable;

    public int Count(int classId)
    {
        int n = 0;
        foreach (var entry in Objects)
            if (entry.ClassId == classId)
                n++;
        return n;
    }

    public static UnityAssetIndex Build(string path)
    {
        var index = new UnityAssetIndex();
        using var stream = File.OpenRead(path);
        Span<byte> head = stackalloc byte[8];
        int got = stream.Read(head);
        int bom = got >= 3 && head[0] == 0xEF && head[1] == 0xBB && head[2] == 0xBF ? 3 : 0;
        if (got - bom < 5 || !head.Slice(bom, 5).SequenceEqual("%YAML"u8))
        {
            index.Binary = true;
            stream.Dispose();
            if (UnitySerializedFile.ReadTable(path) is { } table)
            {
                index.Readable = true;
                foreach (var entry in table.Objects)
                {
                    index.ById.TryAdd(entry.PathId, index.Objects.Count);
                    index.Objects.Add(new Entry(entry.ClassId, entry.PathId, entry.Start, entry.Start + entry.Size));
                }
            }
            return index;
        }
        stream.Position = 0;
        long length = stream.Length;
        var buffer = new byte[1 << 20];
        long offset = 0;
        int count = 0;
        while (true)
        {
            int read = stream.Read(buffer, count, buffer.Length - count);
            count += read;
            bool end = read == 0;
            int from = 0;
            while (true)
            {
                int at = buffer.AsSpan(from, count - from).IndexOf(Marker);
                if (at < 0)
                    break;
                at += from;
                int lineEnd = buffer.AsSpan(at + 1, count - at - 1).IndexOf((byte)'\n');
                if (lineEnd < 0 && !end)
                {
                    from = at;
                    break;
                }
                var line = Encoding.ASCII.GetString(buffer, at + 1, lineEnd < 0 ? count - at - 1 : lineEnd).TrimEnd('\r');
                index.Add(line, offset + at + 1);
                from = at + 1;
            }
            if (end)
                break;
            int keep = System.Math.Max(from, count - 256);
            Buffer.BlockCopy(buffer, keep, buffer, 0, count - keep);
            offset += keep;
            count -= keep;
        }
        for (int i = 0; i < index.Objects.Count; i++)
        {
            var e = index.Objects[i];
            index.Objects[i] = e with { End = i + 1 < index.Objects.Count ? index.Objects[i + 1].Start : length };
        }
        index.HeaderBytes = index.Objects.Count > 0 ? index.Objects[0].Start : length;
        return index;
    }

    // "--- !u!<class> &<fileID>[ stripped]"
    private void Add(string line, long start)
    {
        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3 || !parts[2].StartsWith('&')
            || !int.TryParse(parts[1].AsSpan(3), NumberStyles.Integer, CultureInfo.InvariantCulture, out int classId)
            || !long.TryParse(parts[2].AsSpan(1), NumberStyles.Integer, CultureInfo.InvariantCulture, out long fileId))
            return;
        ById.TryAdd(fileId, Objects.Count);
        Objects.Add(new Entry(classId, fileId, start, start));
    }

    // fileId 0 reads the main objects, id = class number times 100000. null = the whole file, one object or no main one - xlinka
    private List<int>? Roots(long fileId, HashSet<int> kept, bool orphans)
    {
        var roots = new List<int>();
        if (fileId != 0 && ById.TryGetValue(fileId, out int named))
            roots.Add(named);
        else if (Objects.Count > 1)
            for (int i = 0; i < Objects.Count; i++)
                if (Objects[i].FileId == Objects[i].ClassId * 100000L)
                    roots.Add(i);
        if (roots.Count == 0 || Objects.Count <= 1)
            return null;
        // the file's only controller, or trees with no controller, keep every animator part in it, orphans too as before
        int controllers = Count(91);
        kept.UnionWith(roots);
        if (orphans && (roots.Exists(r => Objects[r].ClassId == 91) && controllers == 1 || controllers == 0 && roots.TrueForAll(r => Objects[r].ClassId == 206)))
            for (int i = 0; i < Objects.Count; i++)
                if (Objects[i].ClassId is 1107 or 1102 or 1101 or 1109 or 206 && kept.Add(i))
                    roots.Add(i);
        return roots;
    }

    // orphans false keeps a lone controller to what it points at, a bake's file holds other controllers' parts too - xlinka
    public string? Read(string path, string guid, long fileId, bool orphans = true)
    {
        if (Binary)
            return Readable ? ReadBinary(path, guid, fileId, orphans) : null;
        var kept = new HashSet<int>();
        if (Roots(fileId, kept, orphans) is not { } roots)
            return new FileInfo(path).Length <= MaxObjectBytes ? File.ReadAllText(path, Encoding.UTF8) : null;

        using var stream = File.OpenRead(path);
        var texts = new Dictionary<int, string>();
        var local = new Dictionary<int, (UnityDocument Doc, HashSet<long> Ids)>();
        var queue = new Queue<int>(roots);
        while (queue.TryDequeue(out int i))
        {
            var text = Slice(stream, Objects[i]);
            if (text == null)
                return null;
            texts[i] = text;
            if (LocalRefs(text) is not { } found)
                continue;
            local[i] = found;
            foreach (long id in found.Ids)
            {
                int j = ById[id];
                if (!kept.Contains(j) && Owns(Objects[i].ClassId, Objects[j].ClassId))
                {
                    kept.Add(j);
                    queue.Enqueue(j);
                }
            }
        }

        var header = Slice(stream, new Entry(0, 0, 0, HeaderBytes)) ?? "";
        var sb = new StringBuilder(header);
        foreach (int i in kept.Order())
        {
            // written out again only when it points outside what was kept, those pointers then name this file
            var outside = local.TryGetValue(i, out var refs) ? refs.Ids.Where(id => !kept.Contains(ById[id])).ToHashSet() : null;
            if (outside is not { Count: > 0 })
            {
                sb.Append(texts[i]);
                continue;
            }
            sb.Append(UnityYamlWriter.Write(refs.Doc, map =>
                map["guid"]?.Text is not { Length: > 0 } && map["fileID"]?.Long() is long id && outside.Contains(id)
                    ? "{fileID: " + id.ToString(CultureInfo.InvariantCulture) + ", guid: " + guid + ", type: 2}"
                    : null));
        }
        return sb.ToString();
    }

    // the same objects and pointer rewrites as the text path, each binary object turned into its text form first - xlinka
    private string? ReadBinary(string path, string guid, long fileId, bool orphans)
    {
        if (Serialized(path) is not { } file)
            return null;
        try
        {
            var kept = new HashSet<int>();
            var roots = Roots(fileId, kept, orphans);
            if (roots == null)
            {
                roots = Enumerable.Range(0, Objects.Count).ToList();
                kept.UnionWith(roots);
            }
            var docs = new Dictionary<int, UnityDocument>();
            var local = new Dictionary<int, HashSet<long>>();
            var queue = new Queue<int>(roots);
            while (queue.TryDequeue(out int i))
            {
                if (file.ReadDocument(file.Objects[i]) is not { } doc)
                    return null;
                docs[i] = doc;
                var ids = new HashSet<long>();
                Walk(doc.Body, ids, 0);
                if (ids.Count == 0)
                    continue;
                local[i] = ids;
                foreach (long id in ids)
                {
                    int j = ById[id];
                    if (!kept.Contains(j) && Owns(Objects[i].ClassId, Objects[j].ClassId))
                    {
                        kept.Add(j);
                        queue.Enqueue(j);
                    }
                }
            }
            var sb = new StringBuilder("%YAML 1.1\n%TAG !u! tag:unity3d.com,2011:\n");
            foreach (int i in kept.Order())
            {
                var outside = local.TryGetValue(i, out var refs) ? refs.Where(id => !kept.Contains(ById[id])).ToHashSet() : null;
                sb.Append(UnityYamlWriter.Write(docs[i], map =>
                    outside is { Count: > 0 } && map["guid"]?.Text is not { Length: > 0 } && map["fileID"]?.Long() is long id && outside.Contains(id)
                        ? "{fileID: " + id.ToString(CultureInfo.InvariantCulture) + ", guid: " + guid + ", type: 2}"
                        : null));
            }
            return sb.ToString();
        }
        catch (Exception ex) when (ex is InvalidDataException or IndexOutOfRangeException or ArgumentOutOfRangeException or ArgumentException
            or OverflowException or InvalidOperationException)
        {
            return null;
        }
    }

    // one object as nodes, binary data stays its stored bytes. fileId 0 = the main object, else the first of the class
    public UnityDocument? Document(string path, long fileId, int classId)
    {
        if (!Binary || !Readable || Serialized(path) is not { } file)
            return null;
        int at = -1;
        if (fileId != 0 && ById.TryGetValue(fileId, out int named))
            at = named;
        else
            for (int i = 0; i < Objects.Count && at < 0; i++)
                if (Objects[i].FileId == Objects[i].ClassId * 100000L && (classId == 0 || Objects[i].ClassId == classId))
                    at = i;
        for (int i = 0; i < Objects.Count && at < 0; i++)
            if (Objects[i].ClassId == classId)
                at = i;
        if (at < 0)
            return null;
        try
        {
            return file.ReadDocument(file.Objects[at]);
        }
        catch (Exception ex) when (ex is InvalidDataException or IndexOutOfRangeException or ArgumentOutOfRangeException or ArgumentException or OverflowException)
        {
            return null;
        }
    }

    // the whole binary file, kept while something still holds it
    private UnitySerializedFile? Serialized(string path)
    {
        if (_serialized != null && _serialized.TryGetTarget(out var known))
            return known;
        var file = UnitySerializedFile.Read(path);
        if (file == null || file.Objects.Count != Objects.Count)
            return null;
        _serialized = new WeakReference<UnitySerializedFile>(file);
        return file;
    }

    // pointers with no guid to other objects in this file, from the parsed object so any layout works
    private (UnityDocument Doc, HashSet<long> Ids)? LocalRefs(string text)
    {
        bool any = false;
        foreach (Match m in AnyFileId.Matches(text))
        {
            if (long.TryParse(m.Groups[1].ValueSpan, NumberStyles.Integer, CultureInfo.InvariantCulture, out long id) && id != 0 && ById.ContainsKey(id))
            {
                any = true;
                break;
            }
        }
        if (!any || UnityYaml.Parse(text) is not { Count: > 0 } docs)
            return null;
        var ids = new HashSet<long>();
        Walk(docs[0].Body, ids, 0);
        return ids.Count > 0 ? (docs[0], ids) : null;
    }

    private void Walk(UnityNode node, HashSet<long> ids, int depth)
    {
        if (depth > 64)
            return;
        if (node is UnityMap map)
        {
            if (UnityYamlWriter.IsRef(map))
            {
                if (map["guid"]?.Text is not { Length: > 0 } && map["fileID"]?.Long() is long id and not 0 && ById.ContainsKey(id))
                    ids.Add(id);
                return;
            }
            foreach (var entry in map.Entries)
                Walk(entry.Value, ids, depth + 1);
        }
        else if (node is UnitySeq seq)
        {
            foreach (var item in seq.Items)
                Walk(item, ids, depth + 1);
        }
    }

    private static string? Slice(FileStream stream, Entry entry)
    {
        long size = entry.End - entry.Start;
        if (size < 0 || size > MaxObjectBytes)
            return null;
        var bytes = new byte[size];
        stream.Position = entry.Start;
        stream.ReadExactly(bytes);
        return Encoding.UTF8.GetString(bytes);
    }

    // an animator's machines, states, transitions, trees and state scripts go with it, a clip or material is its own - xlinka
    internal static bool Owns(int from, int to) => from switch
    {
        91 or 1107 or 1102 or 1101 or 1109 => to is 1107 or 1102 or 1101 or 1109 or 206 || to == 114 && from is 1107 or 1102,
        206 => to == 206,
        _ => false,
    };
}
