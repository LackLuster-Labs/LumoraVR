// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Network;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Network/sACN/Known Universes", Capability.Web, Description = "What sources on the network say they carry now, while a receiver has Listen For Universes on: lists side by side. Empty on any machine but the one handling the receiver.",
    Keywords = "sacn, e1.31, dmx, light, lighting, discovery, universe discovery, list")]
public sealed class SacnKnownUniverses : ReadNode
{
    [return: Port("universes")]
    public static ScriptList<int> Run(ScriptContext ctx, SacnReceiver? receiver, out ScriptList<string> names, out ScriptList<string> sourceIds, out int count)
    {
        var universes = new ScriptList<int>(ctx.Collections);
        names = new ScriptList<string>(ctx.Collections);
        sourceIds = new ScriptList<string>(ctx.Collections);
        count = 0;
        if (receiver == null)
            return universes;
        foreach (var row in receiver.KnownUniverses())
        {
            universes.Add(row.Universe);
            names.Add(row.SourceName);
            sourceIds.Add(row.SourceId);
            count++;
        }
        return universes;
    }
}
