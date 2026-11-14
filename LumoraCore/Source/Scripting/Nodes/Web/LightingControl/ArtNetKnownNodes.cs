// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Network;
using Lumora.Core.Networking.ArtNet;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// same rows as Find Nodes, one per output port. a device with no outputs is one row with universe -1
[Node("Network/Art-Net/Known Nodes", Capability.Web, Description = "What a sender knows is on the network, from Keep Polling and its last Find Nodes: lists side by side, one row for each output port. Empty on any machine but the one handling the sender.",
    Keywords = "artnet, dmx, light, lighting, poll, discover, search, list, devices")]
public sealed class ArtNetKnownNodes : ReadNode
{
    [return: Port("addresses")]
    public static ScriptList<string> Run(ScriptContext ctx, ArtNetSender? sender, out ScriptList<string> names, out ScriptList<int> universes, out ScriptList<int> binds, out int count, out bool polling, out string error)
    {
        var addresses = new ScriptList<string>(ctx.Collections);
        names = new ScriptList<string>(ctx.Collections);
        universes = new ScriptList<int>(ctx.Collections);
        binds = new ScriptList<int>(ctx.Collections);
        polling = sender?.IsPolling.Value == true;
        error = sender?.PollError.Value ?? string.Empty;
        var rows = sender == null ? new System.Collections.Generic.List<(ArtNetNodeInfo Row, int Bind)>() : ArtNetNodeRows.WithBinds(sender.KnownNodes());
        foreach (var (row, bind) in rows)
        {
            addresses.Add(row.Address);
            names.Add(row.Name);
            universes.Add(row.Universe);
            binds.Add(bind);
        }
        count = rows.Count;
        return addresses;
    }
}
