// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Networking.ArtNet;

// Channels points into the datagram, dead once the consumer returns
public readonly ref struct ArtDmxPacket
{
    public readonly byte Sequence;
    public readonly byte Physical;
    public readonly int Universe;
    public readonly ReadOnlySpan<byte> Channels;

    public ArtDmxPacket(byte sequence, byte physical, int universe, ReadOnlySpan<byte> channels)
    {
        Sequence = sequence;
        Physical = physical;
        Universe = universe;
        Channels = channels;
    }
}
