// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Net;

namespace Lumora.Core.Networking.Udp;

// ports own thread. decode and keep what the world update needs in LatestByKey. no world access, span is gone on return
public interface IUdpConsumer
{
    void Received(ReadOnlySpan<byte> datagram, IPAddress from);
}
