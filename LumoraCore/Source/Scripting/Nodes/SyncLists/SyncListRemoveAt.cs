// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Networking.Sync;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("World/Lists/Remove At", Capability.WorldWrite, Description = "Takes the entry at index out of a component's list and moves the rest back. A driven entry stays.",
    Keywords = "delete at, erase at, remove item, remove point, pop, array, synced list")]
public sealed class SyncListRemoveAt : ActionNode
{
    [return: Port("removed")]
    public static bool Run(ScriptContext ctx, ISyncList? list, int index)
        => ScriptSyncLists.RemoveAt(ctx, list, index);
}
