// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Lumora.Core.Components.Utility;
using Lumora.Core.Logging;
using Lumora.Core.Persistence;

namespace Lumora.Core.Assets.Interop;

// a package can carry whole saved objects as files, say a tool its menu spawns. each one goes into the local store
// as its own package holding every file it uses that this package carries, and a press on the menu entry that
// opened the file brings it in through the normal import - xlinka
public static partial class PackageObjectImporter
{
    private const string ImportFileCall = "OnImportFile";

    private sealed class StoredObject
    {
        public Slot Slot = null!;
        public string Signature = string.Empty;
        public string FileId = string.Empty;
        public string Name = string.Empty;
        public Uri? Url;
        public bool FromLink;
    }

    private static Uri? StoredLinkTarget(DataTreeDictionary data)
        => (data.TryGetNode("Target") as DataTreeDictionary)?.TryGetNode("Data") is DataTreeValue { Value: string link }
            && link.TrimStart('@') is { } plain && plain.StartsWith("packdb:", StringComparison.OrdinalIgnoreCase)
            && Uri.TryCreate(plain, UriKind.Absolute, out var target) ? target : null;

    private static async Task KeepStoredObjectsAsync(PackageArchive archive, BuildContext context)
    {
        if (context.StoredFiles.Count == 0)
            return;
        // the file and its bytes sit side by side on one slot
        var bytesOn = new Dictionary<Slot, Uri>();
        foreach (var (slot, type, data) in context.StoredFiles)
        {
            if (type == "StaticBinary" && (data.TryGetNode("URL") as DataTreeDictionary)?.TryGetNode("Data") is DataTreeValue { IsUrl: true } url
                && url.ExtractUrl() is { } address)
                bytesOn[slot] = address;
        }
        var found = new List<StoredObject>();
        foreach (var (slot, type, data) in context.StoredFiles)
        {
            if (type == "InventoryLink" && !slot.IsDestroyed)
            {
                string? linked = PackageArchive.ContentSignatureOf(StoredLinkTarget(data));
                if (linked != null && IsObjectGraph(archive, linked))
                    found.Add(new StoredObject { Slot = slot, Signature = linked, FromLink = true });
                else
                    Logger.Log($"Package import: the link on '{slot.SlotName.Value}' points at no object this package carries, left out");
                continue;
            }
            if (type != "FileMetadata" || slot.IsDestroyed)
                continue;
            string? signature = bytesOn.TryGetValue(slot, out var address) ? PackageArchive.ContentSignatureOf(address) : null;
            if (signature == null || !IsObjectGraph(archive, signature))
            {
                Logger.Log($"Package import: the file on '{slot.SlotName.Value}' is no object this package carries, left out");
                continue;
            }
            found.Add(new StoredObject
            {
                Slot = slot,
                Signature = signature,
                FileId = (data.TryGetNode("ID") as DataTreeValue)?.Value?.ToString() ?? string.Empty,
            });
        }
        if (found.Count == 0)
            return;

        await WorldContext.ToBackground();
        var db = Engine.Current?.LocalDB;
        string extension = Path.GetExtension(archive.SourcePath) is { Length: > 1 } own ? own : ".bin";
        foreach (var stored in found)
        {
            try
            {
                var (bytes, name) = PackStoredObject(archive, stored.Signature);
                stored.Name = CleanName(name);
                if (db != null && await db.SaveAssetAsync(bytes, extension, writeIndex: false).ConfigureAwait(false) is { } local)
                    stored.Url = new Uri(local);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException)
            {
                Logger.Warn($"Package import: the object on '{stored.Slot.SlotName.Value}' could not be kept: {ex.Message}");
            }
        }
        if (db != null)
            await db.SaveRecordsAsync().ConfigureAwait(false);
        await WorldContext.ToWorld();

        foreach (var stored in found)
        {
            if (stored.Url == null || stored.Slot.IsDestroyed)
                continue;
            var spawner = stored.Slot.AttachComponent<StoredObjectSpawner>();
            spawner.URL.Value = stored.Url;
            spawner.ObjectName.Value = stored.Name;
            context.Result.ComponentsAttached++;
            PressInto(stored, context);
        }
    }

    private static void PressInto(StoredObject stored, BuildContext context)
    {
        // a link sits on or right under the entry that opens it
        if (stored.FromLink)
        {
            foreach (var (entry, _) in context.MenuEntries)
            {
                if (entry.IsDestroyed || (entry.Slot != stored.Slot && entry.Slot != stored.Slot.Parent))
                    continue;
                entry.Slot.AttachComponent<PressRelay>().Target.Target = stored.Slot;
                context.Result.ComponentsAttached++;
                break;
            }
            return;
        }
        if (stored.FileId.Length == 0)
            return;
        foreach (var (entry, data) in context.MenuEntries)
        {
            if (entry.IsDestroyed || entry.Slot == stored.Slot
                || (data.TryGetNode("Pressed") as DataTreeDictionary)?.TryGetNode("Data") is not DataTreeDictionary call
                || (call.TryGetNode("Method") as DataTreeValue)?.Value as string != ImportFileCall
                || !string.Equals((call.TryGetNode("Target") as DataTreeValue)?.Value as string, stored.FileId, StringComparison.OrdinalIgnoreCase))
                continue;
            var relay = entry.Slot.AttachComponent<PressRelay>();
            relay.Target.Target = stored.Slot;
            context.Result.ComponentsAttached++;
        }
        // a graph a button runs can end in opening the file, the press on that entry brings the object in too
        foreach (var entry in EntriesOpeningThroughGraphs(stored.FileId, context))
        {
            entry.Slot.AttachComponent<PressRelay>().Target.Target = stored.Slot;
            context.Result.ComponentsAttached++;
        }
    }

    private static string? NodeRef(DataTreeDictionary node, string member)
        => (node.TryGetNode(member) as DataTreeDictionary)?.TryGetNode("Data") is DataTreeValue { Value: string id } && id.Length > 0 ? id : null;

    // each button node's presses followed through the graph, a dozen nodes deep, to a method call that opens this file
    private static List<Components.UI.ContextMenuEntry> EntriesOpeningThroughGraphs(string fileId, BuildContext context)
    {
        var entries = new List<Components.UI.ContextMenuEntry>();
        var nodes = new Dictionary<string, DataTreeDictionary>(StringComparer.OrdinalIgnoreCase);
        foreach (var record in context.Graphs.Nodes)
        {
            if ((record.Data.TryGetNode("ID") as DataTreeValue)?.Value is string id)
                nodes[id] = record.Data;
        }
        bool Opens(DataTreeDictionary node)
        {
            if (NodeRef(node, "Method") is not { } method || !nodes.TryGetValue(method, out var global)
                || (global.TryGetNode("Delegate") as DataTreeDictionary)?.TryGetNode("Data") is not DataTreeDictionary call)
                return false;
            return (call.TryGetNode("Method") as DataTreeValue)?.Value as string == ImportFileCall
                && string.Equals((call.TryGetNode("Target") as DataTreeValue)?.Value as string, fileId, StringComparison.OrdinalIgnoreCase);
        }
        foreach (var record in context.Graphs.Nodes)
        {
            if (!record.Encoded.Contains(".ButtonEvents", StringComparison.Ordinal) || NodeRef(record.Data, "Pressed") is not { } first)
                continue;
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var walk = new Queue<(string Id, int Depth)>();
            walk.Enqueue((first, 0));
            bool opens = false;
            while (walk.Count > 0 && !opens)
            {
                var (id, depth) = walk.Dequeue();
                if (!seen.Add(id) || !nodes.TryGetValue(id, out var node))
                    continue;
                if (Opens(node))
                {
                    opens = true;
                    break;
                }
                if (depth >= 12)
                    continue;
                foreach (var (name, _) in node.Children)
                {
                    if (NodeRef(node, name) is { } next && nodes.ContainsKey(next))
                        walk.Enqueue((next, depth + 1));
                }
            }
            if (!opens || NodeRef(record.Data, "Button") is not { } button)
                continue;
            if (nodes.TryGetValue(button, out var reference) && NodeRef(reference, "Reference") is { } held)
                button = held;
            if (context.ById.TryGetValue(button, out var element) && element is Components.UI.ContextMenuEntry entry && !entry.IsDestroyed
                && !entries.Contains(entry))
                entries.Add(entry);
        }
        return entries;
    }

    private static bool IsObjectGraph(PackageArchive archive, string signature)
    {
        byte[] head;
        lock (archive)
        {
            if (!archive.HasAsset(signature))
                return false;
            head = archive.PeekAsset(signature, 4);
        }
        return head.Length == 4 && head[0] == 'F' && head[1] == 'r' && head[2] == 'D' && head[3] == 'T';
    }

    private static (byte[] Bytes, string Name) PackStoredObject(PackageArchive archive, string signature)
    {
        var wanted = new List<string> { signature };
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { signature };
        string name = string.Empty;
        for (int i = 0; i < wanted.Count; i++)
        {
            if (!IsObjectGraph(archive, wanted[i]))
                continue;
            byte[] bytes;
            lock (archive)
                bytes = archive.ReadAsset(wanted[i]);
            var graph = PackageGraphReader.Read(bytes);
            if (i == 0)
                name = (((graph.TryGetNode("Object") as DataTreeDictionary)?.TryGetNode("Name") as DataTreeDictionary)?.TryGetNode("Data") as DataTreeValue)?.Value as string ?? string.Empty;
            foreach (var node in graph.EnumerateTree())
            {
                if (node is DataTreeValue { IsUrl: true } value && PackageArchive.ContentSignatureOf(value.ExtractUrl()) is { } used
                    && seen.Add(used) && archive.HasAsset(used))
                    wanted.Add(used);
            }
        }
        lock (archive)
            return (archive.Extract(name, signature, wanted), name);
    }
}
