// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// empty for a component the script can't see
[Node("World/Lists/List Names", Capability.WorldRead, Hidden = true, Description = "Retired: the inspector lists a component's lists, and a reference variable of type SyncList read with Read Variable reaches one. The names of the lists List Named reaches on a component, in the inspector's order, as a new list.")]
public sealed class ListNames : ReadNode
{
    [return: Port("names")]
    public static ScriptList<string> Run(ScriptContext ctx, Component? component)
    {
        var names = new ScriptList<string>(ctx.Collections);
        if (!ScriptReads.Visible(ctx, component))
            return names;
        for (int i = 0; i < component!.SyncMemberCount; i++)
        {
            if (ListNamed.Reachable(component, i, out var list) && ScriptSyncLists.Readable(ctx, list))
                names.Add(component.GetSyncMemberName(i));
        }
        return names;
    }
}
