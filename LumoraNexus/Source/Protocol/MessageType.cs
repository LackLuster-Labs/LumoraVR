// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Nexus.Protocol;

public enum MessageType : byte
{
    // join, leave, grant, etc.
    Control = 0,

    // incremental property changes, 1-5KB typical
    Delta = 1,

    // full object state, 10KB-1MB typical. sent to new users or for conflict resolution
    Full = 2,

    // transforms, audio etc at 60+ Hz
    Stream = 3,

    Confirmation = 4
}
