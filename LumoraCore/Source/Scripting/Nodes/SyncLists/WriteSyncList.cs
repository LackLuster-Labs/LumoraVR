// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Networking.Sync;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("World/Lists/Write List", Capability.WorldWrite, Description = "Makes a component's list hold exactly a Loom list's items in order, like points worked out for a convex hull. Equal entries stay, the rest are set, added or taken off the end. A driven entry refuses it.",
    Keywords = "set list, replace list, assign list, write array, set array, copy into, set points, write points, vertices, push list, synced list")]
public sealed class WriteSyncList<T> : ActionNode
{
    public static void Run(ScriptContext ctx, ISyncList? list, ScriptList<T>? items)
        => ScriptSyncLists.Write(ctx, list, items);
}
