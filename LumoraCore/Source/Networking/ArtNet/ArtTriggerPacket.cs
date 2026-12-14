// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Networking.ArtNet;

// Data points into the datagram, dead once the consumer returns
// Oem picks whose nodes take it, Key/SubKey only have protocol meaning when Oem is AnyMaker
public readonly ref struct ArtTriggerPacket
{
    public readonly int Oem;
    public readonly byte Key;
    public readonly byte SubKey;
    public readonly ReadOnlySpan<byte> Data;

    public ArtTriggerPacket(int oem, byte key, byte subKey, ReadOnlySpan<byte> data)
    {
        Oem = oem;
        Key = key;
        SubKey = subKey;
        Data = data;
    }
}
