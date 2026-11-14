// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Networking.Sync;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("World/Lists/Is Empty", Capability.WorldRead, Description = "True for a component's list with no entries, and for no list. This one reads a component's list; the Is Empty under Data/Lists takes a list made in the graph.",
    Keywords = "has items, zero length, array, synced list")]
public sealed class SyncListIsEmpty : ReadNode
{
    [return: Port("empty")]
    public static bool Run(ScriptContext ctx, ISyncList? list)
        => !ScriptSyncLists.Readable(ctx, list) || list!.Count == 0;
}
