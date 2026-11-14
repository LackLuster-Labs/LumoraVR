// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Networking.Sync;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("World/Lists/Add", Capability.WorldWrite, Description = "Puts item at the end of a component's list, judged like Set Field.",
    Keywords = "append, push, add item, add entry, add point, add vertex, array, synced list")]
public sealed class SyncListAdd<T> : ActionNode
{
    public static void Run(ScriptContext ctx, ISyncList? list, T item)
        => ScriptSyncLists.Insert(ctx, list, 0, atEnd: true, item);
}
