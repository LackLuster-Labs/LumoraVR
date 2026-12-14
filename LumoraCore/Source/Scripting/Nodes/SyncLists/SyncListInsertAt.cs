// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Networking.Sync;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("World/Lists/Insert At", Capability.WorldWrite, Description = "Puts item at index in a component's list and moves the rest along; an index equal to the count adds at the end.",
    Keywords = "insert, insert item, insert point, array, synced list")]
public sealed class SyncListInsertAt<T> : ActionNode
{
    [return: Port("inserted")]
    public static bool Run(ScriptContext ctx, ISyncList? list, int index, T item)
        => ScriptSyncLists.Insert(ctx, list, index, atEnd: false, item);
}
