// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Nexus.Transport.PortMapping;

public interface IRouterForwarded
{
    string Scheme { get; }

    PortMapper? PortMapper { get; }

    // raised off the main thread when the forward starts, moves or ends
    event Action? PortMappingChanged;

    void StartPortMapping();

    // removes the forward before returning, blocks up to 2s
    void StopPortMapping();
}
