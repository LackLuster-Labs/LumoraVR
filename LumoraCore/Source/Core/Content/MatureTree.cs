// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components;
using Lumora.Core.Components.Avatar;
using Lumora.Core.Persistence;

namespace Lumora.Core;

// cuts saved trees before anything is made or any asset fetched. reads only, any thread
// an unreadable Item Info counts as unmarked
public static class MatureTree
{
    private static readonly string InfoType = typeof(ItemInfo).FullName!;
    private static readonly string AvatarType = typeof(AvatarForm).FullName!;
    private static readonly string SettingsType = typeof(WorldSettings).FullName!;

    // Whole = the root itself is marked. Avatar = a cut part holds the AvatarForm
    public readonly record struct Cut(DataTreeDictionary Tree, bool Whole, int Parts, bool Avatar)
    {
        public bool Changed => Whole || Parts > 0;
    }

    public static bool Marked(DataTreeNode? slot)
    {
        if (slot is not DataTreeDictionary node || node.TryGetList("Components") is not { } components)
            return false;
        foreach (var entry in components.Children)
        {
            if (IsType(entry, InfoType) && entry is DataTreeDictionary info && info.TryGetDictionary("Data") is { } data
                && ReadBool(data, nameof(ItemInfo.Mature)))
                return true;
        }
        return false;
    }

    // never changes the tree passed in, the clipboard pastes the same one again later
    public static Cut Item(DataTreeDictionary item)
    {
        var root = item.TryGetNode("Object");
        if (Marked(root))
            return new Cut(item, true, 1, Holds(root, AvatarType));

        var cut = new List<DataTreeNode>();
        var keptRoot = root == null ? null : Without(root, cut);
        DataTreeList? keptDeps = null;
        if (item.TryGetList("Dependencies") is { } deps)
        {
            keptDeps = new DataTreeList();
            foreach (var dep in deps.Children)
            {
                if (Marked(dep))
                    cut.Add(dep);
                else
                    keptDeps.Add(Without(dep, cut));
            }
        }
        if (cut.Count == 0)
            return new Cut(item, false, 0, false);

        bool avatar = false;
        foreach (var part in cut)
            avatar |= Holds(part, AvatarType);

        var extras = new List<DataTreeNode>();
        if (keptDeps != null)
            extras.AddRange(keptDeps.Children);
        if (item.TryGetList("Assets") is { } assets)
            extras.AddRange(assets.Children);
        var drop = OnlyUsedBy(cut, keptRoot, extras);

        var copy = new DataTreeDictionary();
        foreach (var (key, value) in item.Children)
        {
            switch (key)
            {
                case "Object":
                    if (keptRoot != null)
                        copy.Add(key, keptRoot);
                    break;
                case "Dependencies":
                    copy.Add(key, Filtered(keptDeps!, drop));
                    break;
                case "Assets":
                    copy.Add(key, Filtered((DataTreeList)value, drop));
                    break;
                default:
                    copy.Add(key, value);
                    break;
            }
        }
        return new Cut(copy, false, cut.Count, avatar);
    }

    // unlike Item, edits the tree in place. the root is never cut, a world's own 18+ is the session switch
    // finds everything before removing anything, so a throw halfway leaves the tree whole
    public static List<(string Parent, DataTreeNode Part)> World(DataTreeDictionary world)
    {
        var found = new List<(DataTreeList From, string Parent, DataTreeNode Part)>();
        if (world.TryGetNode("Root") is DataTreeDictionary root)
            Find(root, found);
        var cut = new List<(string, DataTreeNode)>(found.Count);
        foreach (var (from, parent, part) in found)
        {
            from.Children.Remove(part);
            cut.Add((parent, part));
        }
        return cut;
    }

    public static bool WorldSaysMature(DataTreeDictionary world)
    {
        if (world.TryGetDictionary("Root") is not { } root || root.TryGetList("Components") is not { } components)
            return false;
        foreach (var entry in components.Children)
        {
            if (IsType(entry, SettingsType) && entry is DataTreeDictionary settings && settings.TryGetDictionary("Data") is { } data
                && ReadBool(data, nameof(WorldSettings.Mature)))
                return true;
        }
        return false;
    }

    // for the TypeVersions stamps a part needs when it's saved back
    public static void TypesIn(DataTreeNode? node, HashSet<string> into)
    {
        switch (node)
        {
            case DataTreeDictionary dictionary:
                if (dictionary.ContainsKey("Data") && dictionary.TryGetNode("Type") is DataTreeValue { Value: string type })
                    into.Add(type);
                foreach (var child in dictionary.Children.Values)
                    TypesIn(child, into);
                break;
            case DataTreeList list:
                foreach (var child in list.Children)
                    TypesIn(child, into);
                break;
        }
    }

    // saved ids are plain strings, so every id a part holds or points at is in here
    public static void Texts(DataTreeNode? node, HashSet<string> into)
    {
        switch (node)
        {
            case DataTreeValue { Value: string text } when text.Length > 0:
                into.Add(text);
                break;
            case DataTreeDictionary dictionary:
                foreach (var child in dictionary.Children.Values)
                    Texts(child, into);
                break;
            case DataTreeList list:
                foreach (var child in list.Children)
                    Texts(child, into);
                break;
        }
    }

    // a marked part under a parent with no saved id stays in, there'd be nowhere to put it back on save
    private static void Find(DataTreeDictionary slot, List<(DataTreeList, string, DataTreeNode)> found)
    {
        if (slot.TryGetList("Children") is not { } children)
            return;
        string? id = slot.TryGetNode("ID") is DataTreeValue { Value: string own } && own.Length > 0 ? own : null;
        foreach (var child in children.Children)
        {
            if (id != null && Marked(child))
                found.Add((children, id, child));
            else if (child is DataTreeDictionary inner)
                Find(inner, found);
        }
    }

    // the same node back when nothing under it was cut
    private static DataTreeNode Without(DataTreeNode node, List<DataTreeNode> cut)
    {
        if (node is not DataTreeDictionary slot || slot.TryGetList("Children") is not { } children)
            return node;
        DataTreeList? kept = null;
        for (int i = 0; i < children.Children.Count; i++)
        {
            var child = children.Children[i];
            DataTreeNode? keep;
            if (Marked(child))
            {
                cut.Add(child);
                keep = null;
            }
            else
                keep = Without(child, cut);
            if (kept == null && !ReferenceEquals(keep, child))
            {
                kept = new DataTreeList();
                for (int j = 0; j < i; j++)
                    kept.Add(children.Children[j]);
            }
            if (kept != null && keep != null)
                kept.Add(keep);
        }
        if (kept == null)
            return node;
        var copy = new DataTreeDictionary();
        foreach (var (key, value) in slot.Children)
            copy.Add(key, key == "Children" ? kept : value);
        return copy;
    }

    // dependencies and assets only the cut parts point at, followed through each other. anything nothing points at
    // stays, the cut only takes what it orphans
    private static HashSet<DataTreeNode> OnlyUsedBy(List<DataTreeNode> cut, DataTreeNode? keptRoot, List<DataTreeNode> extras)
    {
        var drop = new HashSet<DataTreeNode>(ReferenceEqualityComparer.Instance);
        if (extras.Count == 0)
            return drop;
        var ids = new List<HashSet<string>>(extras.Count);
        foreach (var extra in extras)
        {
            var own = new HashSet<string>(StringComparer.Ordinal);
            Ids(extra, own);
            ids.Add(own);
        }

        var used = new HashSet<string>(StringComparer.Ordinal);
        Texts(keptRoot, used);
        var kept = new bool[extras.Count];
        for (bool more = true; more;)
        {
            more = false;
            for (int i = 0; i < extras.Count; i++)
            {
                if (kept[i] || !ids[i].Overlaps(used))
                    continue;
                kept[i] = true;
                more = true;
                Texts(extras[i], used);
            }
        }

        var pointed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var part in cut)
            Texts(part, pointed);
        for (bool more = true; more;)
        {
            more = false;
            for (int i = 0; i < extras.Count; i++)
            {
                if (kept[i] || drop.Contains(extras[i]) || !ids[i].Overlaps(pointed))
                    continue;
                drop.Add(extras[i]);
                more = true;
                Texts(extras[i], pointed);
            }
        }
        return drop;
    }

    // only the ids a node defines, not the ones it points at
    private static void Ids(DataTreeNode? node, HashSet<string> into)
    {
        switch (node)
        {
            case DataTreeDictionary dictionary:
                foreach (var (key, child) in dictionary.Children)
                {
                    if ((key == "ID" || key.EndsWith("-ID", StringComparison.Ordinal)) && child is DataTreeValue { Value: string id } && id.Length > 0)
                        into.Add(id);
                    // list entries' ids, by path under the member
                    else if (key.EndsWith("-IDs", StringComparison.Ordinal))
                        Texts(child, into);
                    else
                        Ids(child, into);
                }
                break;
            case DataTreeList list:
                foreach (var child in list.Children)
                    Ids(child, into);
                break;
        }
    }

    private static DataTreeList Filtered(DataTreeList list, HashSet<DataTreeNode> drop)
    {
        if (drop.Count == 0)
            return list;
        var kept = new DataTreeList();
        foreach (var child in list.Children)
        {
            if (!drop.Contains(child))
                kept.Add(child);
        }
        return kept;
    }

    private static bool Holds(DataTreeNode? node, string type)
    {
        switch (node)
        {
            case DataTreeDictionary dictionary:
                if (IsType(dictionary, type))
                    return true;
                foreach (var child in dictionary.Children.Values)
                {
                    if (Holds(child, type))
                        return true;
                }
                return false;
            case DataTreeList list:
                foreach (var child in list.Children)
                {
                    if (Holds(child, type))
                        return true;
                }
                return false;
            default:
                return false;
        }
    }

    private static bool IsType(DataTreeNode? entry, string type)
        => entry is DataTreeDictionary dictionary && dictionary.ContainsKey("Data")
           && dictionary.TryGetNode("Type") is DataTreeValue { Value: string saved } && saved == type;

    private static bool ReadBool(DataTreeDictionary data, string member)
    {
        if (data.TryGetNode(member) is not { } field)
            return false;
        try
        {
            return DataTreeCoder.Decode<bool>(field);
        }
        catch (Exception)
        {
            return false;
        }
    }
}
