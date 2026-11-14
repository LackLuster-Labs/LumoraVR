// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Networking.Sync;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("World/Lists/Contains", Capability.WorldRead, Description = "Whether an entry equal to item is in a component's list.",
    Keywords = "has, includes, find, array, synced list")]
public sealed class SyncListContains<T> : ReadNode
{
    [return: Port("found")]
    public static bool Run(ScriptContext ctx, ISyncList? list, T item)
        => ScriptSyncLists.Readable(ctx, list) && ScriptSyncLists.Holds<T>(list!) && ScriptSyncLists.IndexOf(list!, item) >= 0;
}
