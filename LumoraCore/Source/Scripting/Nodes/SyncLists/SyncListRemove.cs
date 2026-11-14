// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Networking.Sync;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("World/Lists/Remove", Capability.WorldWrite, Description = "Takes the first entry equal to item out of a component's list; removed is false when none is.",
    Keywords = "delete, erase, remove item, array, synced list")]
public sealed class SyncListRemove<T> : ActionNode
{
    [return: Port("removed")]
    public static bool Run(ScriptContext ctx, ISyncList? list, T item)
        => ScriptSyncLists.Remove(ctx, list, item);
}
