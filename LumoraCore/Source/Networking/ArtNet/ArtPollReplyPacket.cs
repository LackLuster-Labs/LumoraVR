// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Networking.ArtNet;

// one reply, 1 to 4 ports. text is bounded and printable but still untrusted
// Claimed is the address the device reports, maybe not where it replied from
public sealed record ArtPollReplyPacket(string ShortName, string LongName, byte BindIndex, int[] Universes)
{
    public string Claimed { get; init; } = string.Empty;
    public string NodeReport { get; init; } = string.Empty;

    // -1 when the report doesn't follow the protocol's layout
    public int ReportCode { get; init; } = -1;
    public int ReportCounter { get; init; } = -1;
    public int Firmware { get; init; }
    public int Oem { get; init; }
    public int EstaManufacturer { get; init; }
    public int Style { get; init; }

    // empty when the device doesn't report one
    public string Mac { get; init; } = string.Empty;
    public int PortCount { get; init; }
    public int RefreshRate { get; init; }
    public int Status1 { get; init; }
    public int Status2 { get; init; }
    public int Status3 { get; init; }
    public ArtNetPort[] Ports { get; init; } = System.Array.Empty<ArtNetPort>();
}
