// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Components;
using Lumora.Core.Persistence;

namespace Lumora.Core.Security;

// saved-tree reads collect owners only; verify seals after loading - xlinka
public static class SealTree
{
    private static readonly string SealType = typeof(AvatarProtection).FullName!;
    // type name in saves from before the rename
    private const string OldSealType = "Lumora.Core.Components.ItemSeal";

    public static HashSet<string> OwnersIn(DataTreeNode? tree)
    {
        var owners = new HashSet<string>(StringComparer.Ordinal);
        Walk(tree, owners);
        return owners;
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
