// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components;
using Lumora.Core.Persistence;
using Lumora.Nexus.Cloud.Cdn;

namespace Lumora.Core.Security;

// saved-tree reads collect owners only; verify seals after loading - xlinka
public static class SealTree
{
    private static readonly string SealType = typeof(AvatarProtection).FullName!;
    // type name in saves from before the rename
    private const string OldSealType = "Lumora.Core.Components.ItemSeal";
    private static readonly string MarkerType = typeof(ItemProtection).FullName!;
    private static readonly string MarkType = typeof(PackageMark).FullName!;
    private static readonly string PartType = typeof(MarketPart).FullName!;

    public static HashSet<string> OwnersIn(DataTreeNode? tree)
    {
        var owners = new HashSet<string>(StringComparer.Ordinal);
        Walk(tree, owners);
        return owners;
    }

    // every protection, copy marker, package mark and market part mark out of a saved tree. only for a tree that is all
    // the exporters own, PackageRights has the say on that
    internal static int TakeOff(DataTreeNode? node)
    {
        int taken = 0;
        switch (node)
        {
            case DataTreeDictionary dictionary:
                foreach (var child in dictionary.Children.Values)
                    taken += TakeOff(child);
                break;
            case DataTreeList list:
                taken = list.Children.RemoveAll(static child => child is DataTreeDictionary entry && entry.ContainsKey("Data")
                    && entry.TryGetNode("Type") is DataTreeValue { Value: string type }
                    && (type == SealType || type == OldSealType || type == MarkerType || type == MarkType || type == PartType));
                foreach (var child in list.Children)
                    taken += TakeOff(child);
                break;
        }
        return taken;
    }

    // one protection on the saved thing's own root, written as granted, for a tree TakeOff emptied first. the load
    // checks it like any other
    internal static bool PutOn(DataTreeDictionary? tree, SealGrant grant)
    {
        if (tree?.TryGetDictionary("Object") is not { } root)
            return false;
        if (root.TryGetList("Components") is not { } components)
            root.Add("Components", components = new DataTreeList());
        var data = new DataTreeDictionary();
        data.Add(nameof(AvatarProtection.OwnerId), DataTreeCoder.Encode(grant.OwnerId));
        data.Add(nameof(AvatarProtection.KeyId), DataTreeCoder.Encode(grant.KeyId));
        data.Add(nameof(AvatarProtection.ItemId), DataTreeCoder.Encode(grant.ItemId));
        data.Add(nameof(AvatarProtection.Rules), DataTreeCoder.Encode(grant.Rules));
        data.Add(nameof(AvatarProtection.IssuedAt), DataTreeCoder.Encode(grant.IssuedAt));
        data.Add(nameof(AvatarProtection.Signature), DataTreeCoder.Encode(grant.Signature));
        var entry = new DataTreeDictionary();
        entry.Add("Type", DataTreeValue.RawString(SealType));
        entry.Add("Data", data);
        components.Add(entry);
        return true;
    }

    private static void Walk(DataTreeNode? node, HashSet<string> owners)
    {
        switch (node)
        {
            case DataTreeDictionary dictionary:
                if (dictionary.TryGetNode("Type") is DataTreeValue { Value: string type } && (type == SealType || type == OldSealType)
                    && dictionary.TryGetDictionary("Data") is { } data)
                {
                    // unsigned seal is inert, no owner
                    if (Read(data, nameof(AvatarProtection.Signature)).Length > 0)
                        owners.Add(Read(data, nameof(AvatarProtection.OwnerId)));
                    return;
                }
                foreach (var child in dictionary.Children.Values)
                    Walk(child, owners);
                break;
            case DataTreeList list:
                foreach (var child in list.Children)
                    Walk(child, owners);
                break;
        }
    }

    // unreadable field reads empty, an owner no account matches
    private static string Read(DataTreeDictionary data, string member)
    {
        if (data.TryGetNode(member) is not { } field)
            return string.Empty;
        try
        {
            return DataTreeCoder.Decode<string>(field) ?? string.Empty;
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }
}
