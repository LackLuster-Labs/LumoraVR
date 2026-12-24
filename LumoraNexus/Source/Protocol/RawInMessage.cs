// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Buffers;
using Lumora.Nexus.Transport;

namespace Lumora.Nexus.Protocol;

public class RawInMessage
{
    public byte[] Data { get; set; } = null!;
    public int Offset { get; set; }
    public int Length { get; set; }
    public IConnection Sender { get; set; } = null!;
    // Stopwatch ticks at transport handoff
    public long Arrived { get; set; }
    // Data is lent by the transport (IConnection.LendsReceived), Release gives it back
    public bool Lent { get; set; }

    // once the message is read or dropped. Data goes back to the pool once, and only from here
    public void Release()
    {
        if (!Lent)
            return;
        Lent = false;
        var data = Data;
        Data = null!;
        ArrayPool<byte>.Shared.Return(data);
    }
}
