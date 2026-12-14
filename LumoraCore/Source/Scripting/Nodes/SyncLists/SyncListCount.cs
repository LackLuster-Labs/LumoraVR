// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Networking.Sync;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("World/Lists/Count", Capability.WorldRead, Description = "How many entries a component's list holds, any kind of list; 0 for no list or one the script can't see.",
    Keywords = "length, size, number of items, point count, array length, synced list")]
public sealed class SyncListCount : ReadNode
{
    public static int Run(ScriptContext ctx, ISyncList? list)
        => ScriptSyncLists.Readable(ctx, list) ? list!.Count : 0;
}
