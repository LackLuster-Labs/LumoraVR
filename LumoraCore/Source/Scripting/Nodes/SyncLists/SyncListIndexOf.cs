// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Networking.Sync;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("World/Lists/Index Of", Capability.WorldRead, Description = "Where the first entry equal to item sits in a component's list, 0 first; -1 when none is, or the list holds another type.",
    Keywords = "find, search, position, array, synced list")]
public sealed class SyncListIndexOf<T> : ReadNode
{
    [return: Port("index")]
    public static int Run(ScriptContext ctx, ISyncList? list, T item)
        => ScriptSyncLists.Readable(ctx, list) && ScriptSyncLists.Holds<T>(list!) ? ScriptSyncLists.IndexOf(list!, item) : -1;
}
