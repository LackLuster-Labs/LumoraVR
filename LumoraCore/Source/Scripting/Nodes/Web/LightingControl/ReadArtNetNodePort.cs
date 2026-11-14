// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Network;
using Lumora.Core.Networking.ArtNet;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Network/Art-Net/Read Node Port", Capability.Web, Description = "One port of a known device, 1 to 4: which way it points, its universes, whether it is putting out data, merging, or using sACN. Found is false for a port or device not known.",
    Keywords = "artnet, dmx, light, lighting, poll, reply, port, universe, status, merge")]
public sealed class ReadArtNetNodePort : ReadNode
{
    [return: Port("found")]
    public static bool Run(ArtNetSender? sender, string? address, out bool outputs, out bool inputs, out int protocol, out int outputUniverse, out int inputUniverse,
        out bool outputting, out bool merging, out bool mergesLatest, out bool usesSacn, out bool inputHasData, out bool inputDisabled, int bindIndex = 1, int port = 1)
    {
        ArtNetPort read = default;
        var reply = ArtNetNodeLookup.Find(sender, address, bindIndex);
        bool found = reply != null && port >= 1 && port <= reply.Ports.Length;
        if (found)
            read = reply!.Ports[port - 1];
        outputs = read.Outputs;
        inputs = read.Inputs;
        protocol = read.Protocol;
        outputUniverse = found ? read.OutputUniverse : -1;
        inputUniverse = found ? read.InputUniverse : -1;
        outputting = read.IsOutputting;
        merging = read.IsMerging;
        mergesLatest = read.MergesLatest;
        usesSacn = read.UsesSacn;
        inputHasData = read.InputHasData;
        inputDisabled = read.InputDisabled;
        return found;
    }
}
