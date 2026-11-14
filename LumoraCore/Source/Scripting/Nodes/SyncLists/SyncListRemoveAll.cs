// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Networking.Sync;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("World/Lists/Remove All", Capability.WorldWrite, Description = "Takes every entry equal to item out of a component's list; removed is how many went. One driven match keeps them all.",
    Keywords = "delete all, erase all, filter out, array, synced list")]
public sealed class SyncListRemoveAll<T> : ActionNode
{
    [return: Port("removed")]
    public static int Run(ScriptContext ctx, ISyncList? list, T item)
        => ScriptSyncLists.RemoveAll(ctx, list, item);
}
