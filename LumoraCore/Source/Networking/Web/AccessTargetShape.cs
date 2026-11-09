// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Networking.Web;

public enum AccessTargetShape
{
    Host,
    HostAndPort,
    LocalPort,

    // a whole network, holds a local port to do it, stored like LocalPort
    LocalNetwork,
}
