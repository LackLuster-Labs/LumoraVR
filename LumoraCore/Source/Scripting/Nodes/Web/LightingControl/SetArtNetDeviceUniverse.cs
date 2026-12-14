// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Network;
using Lumora.Core.Networking.ArtNet;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// changes real hardware for good, so it needs its own approval for this device even when sending to it is allowed
[Node("Network/Art-Net/Set Device Universe", Capability.Web, Description = "Points a device's port, 1 to 4, at a universe, which stays changed on the device. A device shares one net and sub-net across its ports. Blank address means the sender's device. Its own yes, which says so.",
    Keywords = "artnet, dmx, light, lighting, artaddress, reprogram, configure, port, patch, net, subnet")]
[Answers("done", "failed", "denied")]
public sealed class SetArtNetDeviceUniverse : AwaitNode<ArtNetDeviceChanged>
{
    public static void Start(AwaitTicket<ArtNetDeviceChanged> ticket, ArtNetSender? sender, string? address, int universe, int port = 1, bool input = false, int bindIndex = 1)
    {
        if (sender == null)
        {
            ticket.Answer("failed", new ArtNetDeviceChanged(string.Empty, string.Empty, "No Art-Net sender"));
            return;
        }
        string? problem = null;
        if (!ArtNetProtocol.IsUniverse(universe))
            problem = $"Universe {universe} is not one of 0 to {ArtNetProtocol.MaxUniverse}";
        else if (port is < 1 or > 4)
            problem = $"Port {port} is not one of 1 to 4";
        else if (bindIndex is < 0 or > 255)
            problem = $"Bind index {bindIndex} is not one of 0 to 255";
        if (problem != null)
        {
            ticket.Answer("failed", new ArtNetDeviceChanged(string.Empty, string.Empty, problem));
            return;
        }
        ArtNetDeviceChanging.Answer(ticket, sender.ChangeDeviceAsync(address, ArtNetCodec.WriteAddressUniverse(bindIndex, port - 1, universe, input), ticket.Cancelled));
    }
}
