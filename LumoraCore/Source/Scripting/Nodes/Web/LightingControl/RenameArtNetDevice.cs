// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Network;
using Lumora.Core.Networking.ArtNet;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// changes real hardware for good, so it needs its own approval for this device even when sending to it is allowed
[Node("Network/Art-Net/Rename Device", Capability.Web, Description = "Changes a device's short and long name, which stay changed on the device. Blank leaves one as it is, blank address means the sender's device. Its own yes, which says so. One change to a device every 2 seconds.",
    Keywords = "artnet, dmx, light, lighting, artaddress, reprogram, configure, name, label")]
[Answers("done", "failed", "denied")]
public sealed class RenameArtNetDevice : AwaitNode<ArtNetDeviceChanged>
{
    public static void Start(AwaitTicket<ArtNetDeviceChanged> ticket, ArtNetSender? sender, string? address, string? newShortName, string? newLongName, int bindIndex = 1)
    {
        if (sender == null)
        {
            ticket.Answer("failed", new ArtNetDeviceChanged(string.Empty, string.Empty, "No Art-Net sender"));
            return;
        }
        string shortText = newShortName ?? string.Empty, longText = newLongName ?? string.Empty;
        string? problem = null;
        if (shortText.Length == 0 && longText.Length == 0)
            problem = "No name to give it";
        else if (shortText.Length > ArtNetCodec.PortNameLength || longText.Length > ArtNetCodec.DeviceLongNameLength)
            problem = $"A short name holds {ArtNetCodec.PortNameLength} characters and a long one {ArtNetCodec.DeviceLongNameLength}";
        else if (!ArtNetCodec.IsPlainAscii(shortText) || !ArtNetCodec.IsPlainAscii(longText))
            problem = "A device's name is plain text";
        else if (bindIndex is < 0 or > 255)
            problem = $"Bind index {bindIndex} is not one of 0 to 255";
        if (problem != null)
        {
            ticket.Answer("failed", new ArtNetDeviceChanged(string.Empty, string.Empty, problem));
            return;
        }
        ArtNetDeviceChanging.Answer(ticket, sender.ChangeDeviceAsync(address, ArtNetCodec.WriteAddressNames(bindIndex, shortText, longText), ticket.Cancelled));
    }
}
