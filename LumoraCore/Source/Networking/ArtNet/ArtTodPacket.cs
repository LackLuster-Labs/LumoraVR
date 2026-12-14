// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Networking.ArtNet;

// one block of a device's fixture table. Uids points into the datagram, 6 bytes each, dead once the consumer returns
public readonly ref struct ArtTodPacket
{
    public readonly int Universe;
    public readonly bool Refused;
    public readonly int Total;
    public readonly int Block;
    public readonly ReadOnlySpan<byte> Uids;

    public ArtTodPacket(int universe, bool refused, int total, int block, ReadOnlySpan<byte> uids)
    {
        Universe = universe;
        Refused = refused;
        Total = total;
        Block = block;
        Uids = uids;
    }
}
