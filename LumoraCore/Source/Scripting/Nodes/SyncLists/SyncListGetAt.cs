// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Networking.Sync;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("World/Lists/Get At", Capability.WorldRead, Description = "The entry at index of a component's list, 0 first; the type's default outside the list or for a list of another type.",
    Keywords = "element, item at, index, get item, get point, array, synced list")]
public sealed class SyncListGetAt<T> : ReadNode
{
    [return: Port("item")]
    public static T? Run(ScriptContext ctx, ISyncList? list, int index)
    {
        if (!ScriptSyncLists.Readable(ctx, list) || !ScriptSyncLists.Holds<T>(list!) || (uint)index >= (uint)list!.Count)
            return default;
        return ScriptSyncLists.Get<T>(ctx, list, index);
    }
}
