// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Nexus.Transport;

public sealed class RawOutMessage
{
    public byte[] Data { get; }
    public int Length { get; }
    public IReadOnlyList<IConnection> Targets { get; }
    public bool UseReliable { get; }
    public bool Background { get; }

    // called once the transport is done with Data, like handing the buffer back to a pool
    public Action OnTransmitted { get; set; } = null!;

    public RawOutMessage(byte[] data, int length, IReadOnlyList<IConnection> targets, bool reliable, bool background)
    {
        Data = data;
        Length = length;
        Targets = targets;
        UseReliable = reliable;
        Background = background;
    }

    public void TransmissionFinished() => OnTransmitted?.Invoke();
}
