// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Core.Networking.Osc;

public abstract class OscPacket
{
    public abstract byte[] ToBytes();

    // depth first through bundles
    public abstract void CollectMessages(List<OscMessage> into);

    // false on anything not well formed OSC, never throws
    public static bool TryRead(ReadOnlySpan<byte> data, out OscPacket? packet) => OscReader.TryRead(data, out packet);
}
