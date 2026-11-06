// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Networking.Dmx;

public enum DmxMergeMode
{
    // HTP, highest level wins. two desks combine without flickering against each other
    Highest,

    // LTP, the last source heard wins
    Latest,
}
