// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Network;
using Lumora.Core.Networking.ArtNet;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// changes real hardware for good, so it needs its own approval for this device even when sending to it is allowed
[Node("Network/Art-Net/Set Device Merge Mode", Capability.Web, Description = "Sets how a device merges two sources: highest level, or the latest when Latest is on. Stays changed on the device. Blank address means the sender's device. Its own yes, which says so.",
    Keywords = "artnet, dmx, light, lighting, artaddress, reprogram, configure, merge, htp, ltp")]
[Answers("done", "failed", "denied")]
public sealed class SetArtNetDeviceMerge : AwaitNode<ArtNetDeviceChanged>
{
    public static void Start(AwaitTicket<ArtNetDeviceChanged> ticket, ArtNetSender? sender, string? address, bool latest = false, int bindIndex = 1)
    {
        if (sender == null)
        {
            ticket.Answer("failed", new ArtNetDeviceChanged(string.Empty, string.Empty, "No Art-Net sender"));
            return;
        }
        if (bindIndex is < 0 or > 255)
        {
            ticket.Answer("failed", new ArtNetDeviceChanged(string.Empty, string.Empty, $"Bind index {bindIndex} is not one of 0 to 255"));
            return;
        }
        ArtNetDeviceChanging.Answer(ticket, sender.ChangeDeviceAsync(address, ArtNetCodec.WriteAddressMerge(bindIndex, latest), ticket.Cancelled));
    }
}
