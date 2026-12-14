// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Networking.ArtNet;

// RDM response unpacked from an ArtRdm. Data points into the datagram, dead once the consumer returns
public readonly ref struct RdmResponse
{
    public readonly long Destination;
    public readonly long Source;
    public readonly byte Transaction;
    public readonly byte ResponseType;
    public readonly int Parameter;
    public readonly ReadOnlySpan<byte> Data;

    public RdmResponse(long destination, long source, byte transaction, byte responseType, int parameter, ReadOnlySpan<byte> data)
    {
        Destination = destination;
        Source = source;
        Transaction = transaction;
        ResponseType = responseType;
        Parameter = parameter;
        Data = data;
    }
}
