// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Networking.Sync;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("World/Lists/Clear", Capability.WorldWrite, Description = "Takes every entry out of a component's list. A driven entry refuses it.",
    Keywords = "empty, reset, remove all, clear points, array, synced list")]
public sealed class SyncListClear : ActionNode
{
    public static void Run(ScriptContext ctx, ISyncList? list)
        => ScriptSyncLists.Clear(ctx, list);
}
