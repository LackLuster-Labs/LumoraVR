// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using System.Linq;
using System.Net;

namespace Lumora.Core.Networking.ArtNet;

// one row per output port, sorted by address then universe. a device with none is one row at -1
public static class ArtNetNodeRows
{
    public static List<ArtNetNodeInfo> From(IEnumerable<ArtNetFoundNode> nodes)
        => WithBinds(nodes).Select(row => row.Row).ToList();

    public static List<(ArtNetNodeInfo Row, int Bind)> WithBinds(IEnumerable<ArtNetFoundNode> nodes)
    {
        var rows = new List<(ArtNetNodeInfo Row, int Bind)>();
        foreach (var node in nodes)
        {
            if (node.Reply.Universes.Length == 0)
                rows.Add((new ArtNetNodeInfo(node.Address, node.Reply.ShortName, -1), node.Reply.BindIndex));
            foreach (int universe in node.Reply.Universes)
                rows.Add((new ArtNetNodeInfo(node.Address, node.Reply.ShortName, universe), node.Reply.BindIndex));
        }
        return rows.OrderBy(row => ToNumber(row.Row.Address)).ThenBy(row => row.Row.Universe).Take(ArtNetLimits.MaxFoundNodes).ToList();
    }

    private static uint ToNumber(string address)
    {
        var bytes = IPAddress.Parse(address).GetAddressBytes();
        return ((uint)bytes[0] << 24) | ((uint)bytes[1] << 16) | ((uint)bytes[2] << 8) | bytes[3];
    }
}
