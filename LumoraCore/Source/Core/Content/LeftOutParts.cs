// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Lumora.Core.Persistence;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core;

// 18+ parts a world load left out, kept as saved and put back under the same parent on every save, so a session that
// isn't 18+ never deletes them from the world file. a field elsewhere pointing into a part comes back empty -xlinka
internal static class LeftOutParts
{
    private sealed class Part
    {
        public RefID Parent;
        public DataTreeNode Node = null!;
        public List<(Guid Id, RefID Element)>? Named;
        public List<(string Type, int Version)>? Versions;
    }

    private static readonly ConditionalWeakTable<World, List<Part>> Kept = new();

    // call before any of the tree loads. null = nothing left out
    public static List<(string Parent, DataTreeNode Part)>? Take(World world, DataTreeDictionary tree)
    {
        try
        {
            if (MatureContent.LoadsMature(world, tree))
                return null;
            var cut = MatureTree.World(tree);
            return cut.Count == 0 ? null : cut;
        }
        catch (Exception ex)
        {
            LumoraLogger.Warn($"18+: checking world '{world.Name}' failed, it loads as it is: {ex.Message}");
            return null;
        }
    }

    // call after the load, parents' saved ids only map to live slots by then. returns how many were left out
    public static int Settle(World world, List<(string Parent, DataTreeNode Part)>? cut, DataTreeDictionary tree, LoadControl control)
    {
        if (cut == null)
            return 0;
        var translator = control.ReferenceTranslator;
        var versions = tree.TryGetDictionary("TypeVersions");
        var parts = Kept.GetValue(world, static _ => new List<Part>());
        foreach (var (parentId, node) in cut)
        {
            if (!Guid.TryParse(parentId, out var parentGuid) || !translator.TryGetLocal(parentGuid, out var parent))
            {
                LumoraLogger.Warn($"18+: a part left out of '{world.Name}' lost its place in the world and won't be saved back");
                continue;
            }
            var part = new Part { Parent = parent, Node = node };
            var texts = new HashSet<string>(StringComparer.Ordinal);
            MatureTree.Texts(node, texts);
            foreach (var text in texts)
            {
                if (text.Length == 36 && Guid.TryParse(text, out var id) && translator.TryGetLocal(id, out var element) && !element.IsNull)
                    (part.Named ??= new List<(Guid, RefID)>()).Add((id, element));
            }
            if (versions != null)
            {
                var types = new HashSet<string>(StringComparer.Ordinal);
                MatureTree.TypesIn(node, types);
                foreach (var type in types)
                {
                    if (versions.TryGetNode(type) is DataTreeValue { IsNull: false } stamp && stamp.Value is IConvertible value)
                        (part.Versions ??= new List<(string, int)>()).Add((type, value.ToInt32(System.Globalization.CultureInfo.InvariantCulture)));
                }
            }
            lock (parts)
                parts.Add(part);
        }
        return cut.Count;
    }

    public static int CountIn(World world)
    {
        if (!Kept.TryGetValue(world, out var parts))
            return 0;
        lock (parts)
            return parts.Count;
    }

    // call while the save assigns ids, before anything is written, so live things a part points at keep the ids it uses
    public static void Name(World world, SaveControl control)
    {
        if (!Kept.TryGetValue(world, out var parts) || world.ReferenceController is not { } controller)
            return;
        lock (parts)
        {
            foreach (var part in parts)
            {
                if (controller.GetObjectOrNull(in part.Parent) is not Slot { IsDestroyed: false })
                    continue;
                if (part.Named != null)
                {
                    foreach (var (id, element) in part.Named)
                    {
                        if (controller.GetObjectOrNull(in element) is { IsDestroyed: false })
                            control.ReferenceTranslator.Associate(element, id);
                    }
                }
                if (part.Versions != null)
                {
                    foreach (var (type, version) in part.Versions)
                        control.RegisterSavedTypeVersion(type, version);
                }
            }
        }
    }

    // a part whose parent was deleted or isn't saved goes with it
    public static void PutBack(World world, DataTreeNode root, SaveControl control)
    {
        if (!Kept.TryGetValue(world, out var parts) || world.ReferenceController is not { } controller)
            return;
        Dictionary<string, DataTreeList>? childLists = null;
        lock (parts)
        {
            foreach (var part in parts)
            {
                if (controller.GetObjectOrNull(in part.Parent) is not Slot { IsDestroyed: false }
                    || !control.ReferenceTranslator.TryGetGlobal(part.Parent, out var parentGuid))
                    continue;
                childLists ??= ChildListsIn(root);
                if (childLists.TryGetValue(parentGuid.ToString(), out var children))
                    children.Add(part.Node);
            }
        }
    }

    private static Dictionary<string, DataTreeList> ChildListsIn(DataTreeNode root)
    {
        var found = new Dictionary<string, DataTreeList>(StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<DataTreeNode>();
        pending.Push(root);
        while (pending.Count > 0)
        {
            if (pending.Pop() is not DataTreeDictionary slot)
                continue;
            if (slot.TryGetList("Children") is not { } children)
                continue;
            if (slot.TryGetNode("ID") is DataTreeValue { Value: string id })
                found[id] = children;
            foreach (var child in children.Children)
                pending.Push(child);
        }
        return found;
    }
}
