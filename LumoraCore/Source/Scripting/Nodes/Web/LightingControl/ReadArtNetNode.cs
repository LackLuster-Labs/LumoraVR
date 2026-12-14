// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Network;
using Lumora.Core.Networking.ArtNet;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// all of this is self-reported by an untrusted device, bounded and printable, nothing more
[Node("Network/Art-Net/Read Node", Capability.Web, Description = "What a device found by Find Nodes or polling says of itself, by its address and bind index. Text is the device's own words. Found is false for an address not known, or on any machine but the one handling the sender.",
    Keywords = "artnet, dmx, light, lighting, poll, reply, name, firmware, report, mac, style")]
public sealed class ReadArtNetNode : ReadNode
{
    [return: Port("found")]
    public static bool Run(ArtNetSender? sender, string? address, out string shortName, out string longName, out string report, out int reportCode, out int firmware,
        out int oem, out int estaManufacturer, out int style, out string mac, out int portCount, out int refreshRate, out string claimedAddress, int bindIndex = 1)
    {
        var reply = ArtNetNodeLookup.Find(sender, address, bindIndex);
        shortName = reply?.ShortName ?? string.Empty;
        longName = reply?.LongName ?? string.Empty;
        report = reply?.NodeReport ?? string.Empty;
        reportCode = reply?.ReportCode ?? -1;
        firmware = reply?.Firmware ?? 0;
        oem = reply?.Oem ?? 0;
        estaManufacturer = reply?.EstaManufacturer ?? 0;
        style = reply?.Style ?? 0;
        mac = reply?.Mac ?? string.Empty;
        portCount = reply?.PortCount ?? 0;
        refreshRate = reply?.RefreshRate ?? 0;
        claimedAddress = reply?.Claimed ?? string.Empty;
        return reply != null;
    }
}
