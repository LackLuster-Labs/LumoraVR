// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Net;

namespace Lumora.Core.Networking.Sacn;

// E1.31 ON THE WIRE
// universes 1 to 63999, each with its own multicast group, receivers also take unicast -xlinka
public static class SacnProtocol
{
    public const int StandardPort = 5568;
    public const int MinUniverse = 1;
    public const int MaxUniverse = 63999;
    public const int DefaultPriority = 100;
    public const int MaxPriority = 200;
    public const int DiscoveryUniverse = 64214;
    public const double DiscoveryIntervalSeconds = 10;

    // levels are start code 0, this one carries per-channel priority
    public const byte StartCodeChannelPriority = 0xDD;

    // seconds of silence before a source counts as gone
    public const double DataLossSeconds = 2.5;

    public static int Port => StandardPort;

    public static bool IsUniverse(int universe) => universe is >= MinUniverse and <= MaxUniverse;

    public static IPAddress GroupOf(int universe)
        => new(new byte[] { 239, 255, (byte)(universe >> 8), (byte)universe });
}
