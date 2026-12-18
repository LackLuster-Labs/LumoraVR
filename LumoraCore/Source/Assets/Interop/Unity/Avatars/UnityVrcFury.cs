// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Assets.Interop.Unity;

// VRCFury settings, the feature and every action it holds are entries in one reference list references.RefIds
// each is a class name + fields pointing at each other by id, a features state is a list of those ids. right mess -xlinka
public static class UnityVrcFury
{
    public readonly record struct Entry(string Class, UnityNode Data);

    public static Dictionary<string, Entry> References(UnityDocument doc)
    {
        var map = new Dictionary<string, Entry>(StringComparer.Ordinal);
        if (doc["references"]?["RefIds"] is not UnitySeq refs)
            return map;
        foreach (var item in refs.Items)
        {
            var rid = item["rid"]?.Text;
            var name = item["type"]?["class"]?.Text;
            if (rid != null && name != null && item["data"] is { } data)
                map[rid] = new Entry(name, data);
        }
        return map;
    }

    // a states actions in order, "state: actions: - rid: ..."
    public static IEnumerable<Entry> Actions(UnityNode? state, Dictionary<string, Entry> references)
    {
        if (state?["actions"] is not UnitySeq actions)
            yield break;
        foreach (var item in actions.Items)
        {
            if (item["rid"]?.Text is { } rid && references.TryGetValue(rid, out var entry))
                yield return entry;
        }
    }

    // includes flipbook pages
    public static IEnumerable<Entry> AllActions(UnityNode? state, Dictionary<string, Entry> references, int depth = 0)
    {
        foreach (var action in Actions(state, references))
        {
            yield return action;
            if (depth < 4 && action.Class == "FlipBookBuilderAction" && action.Data["pages"] is UnitySeq pages)
                foreach (var page in pages.Items)
                    foreach (var inner in AllActions(page["state"], references, depth + 1))
                        yield return inner;
        }
    }

    // GUID of a wrapped asset ref, {objRef: {fileID, guid}, id: "guid|path"}
    public static string? Guid(UnityNode? wrapped)
    {
        if (wrapped == null)
            return null;
        var guid = wrapped["objRef"]?.Ref.Guid;
        if (!string.IsNullOrEmpty(guid))
            return guid;
        var id = wrapped["id"]?.Text;
        if (string.IsNullOrEmpty(id))
            return null;
        int bar = id.IndexOf('|');
        if (bar <= 0)
            return null;
        // "guid:fileID|path" names an object inside the file, keyed the way a plain pointer to it would be
        var head = id[..bar];
        return head.Contains(':') ? UnityRef.KeyOf(UnityRef.GuidOf(head), UnityRef.FileIdOf(head), 2) : head;
    }

    // the path half of a wrapped asset ref, where the project kept the asset
    public static string? Path(UnityNode? wrapped)
    {
        var id = wrapped?["id"]?.Text;
        int bar = id?.IndexOf('|') ?? -1;
        return bar >= 0 && bar < id!.Length - 1 ? id[(bar + 1)..].Trim() : null;
    }
}
