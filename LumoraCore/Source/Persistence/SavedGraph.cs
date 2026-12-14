// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Persistence;

public enum DependencyHandling
{
    // null out every external reference
    BreakExternal,

    // also collects the asset providers the subtree references so the object renders standalone in another world
    CollectAssets,

    // collects every referenced slot recursively, full cross-world copy
    CollectAll,
}

// dictionary holding "Object", "Assets" and "TypeVersions"
public sealed class SavedGraph
{
    public DataTreeDictionary Root { get; }

    public SavedGraph(DataTreeDictionary root) => Root = root;

    public byte[] SaveToBytes() => DataTreeConverter.SaveToBytes(Root);
}
