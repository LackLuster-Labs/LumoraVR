// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Networking.ArtNet;

// Data points into the datagram, dead once the consumer returns
public readonly ref struct ArtNzsPacket
{
    public readonly byte Sequence;
    public readonly byte StartCode;
    public readonly int Universe;
    public readonly ReadOnlySpan<byte> Data;

    public ArtNzsPacket(byte sequence, byte startCode, int universe, ReadOnlySpan<byte> data)
    {
        Sequence = sequence;
        StartCode = startCode;
        Universe = universe;
        Data = data;
    }
}
