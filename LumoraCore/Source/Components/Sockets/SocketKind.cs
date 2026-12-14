// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Sockets;

// hole = in from the front only and it stops somewhere, ring = a plug can go through and in from either side,
// one way ring = through but only from the front
public enum SocketKind
{
    Hole,
    Ring,
    OneWayRing,
}
