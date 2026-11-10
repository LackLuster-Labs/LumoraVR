// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Audio;

// straight from the platform, never guessed from the name. mic, an output device read back, or everything the machine
// plays except us
public enum AudioEndpointKind
{
    Capture,
    OutputLoopback,
    SystemLoopback,
}
