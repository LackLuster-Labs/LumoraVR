// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Nexus.Transport.PortMapping;

// LNL and QUIC sessions forward UDP, TCP sessions forward TCP
public enum PortProtocol
{
    Udp,
    Tcp,
}
