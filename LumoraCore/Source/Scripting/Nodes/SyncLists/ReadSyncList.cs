// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Networking.Sync;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// a copy, later changes to the list dont reach it
[Node("World/Lists/Read List", Capability.WorldRead, Description = "A component's list as a new Loom list, in order. Empty for a list of another type or one the script can't see.",
    Keywords = "get list, copy list, read array, to list, points, vertices, synced list")]
public sealed class ReadSyncList<T> : ReadNode
{
    [return: Port("items")]
    public static ScriptList<T> Run(ScriptContext ctx, ISyncList? list)
    {
        var items = new ScriptList<T>(ctx.Collections);
        if (!ScriptSyncLists.Readable(ctx, list) || !ScriptSyncLists.Holds<T>(list!))
            return items;
        for (int i = 0, count = list!.Count; i < count; i++)
            items.Add(ScriptSyncLists.Get<T>(ctx, list, i));
        return items;
    }
}
