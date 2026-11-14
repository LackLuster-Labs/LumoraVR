// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Networking.Sync;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("World/Lists/Set At", Capability.WorldWrite, Description = "Writes the entry at index of a component's list, judged like Set Field.",
    Keywords = "set element, set item, set index, replace item, set point, set vertex, array, synced list")]
public sealed class SyncListSetAt<T> : ActionNode
{
    [return: Port("replaced")]
    public static bool Run(ScriptContext ctx, ISyncList? list, int index, T item)
        => ScriptSyncLists.SetAt(ctx, list, index, item);
}
