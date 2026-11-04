// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Fluids;

public enum FluidStickMode
{
    // strands, anchors and coat
    Sticky = 0,
    // a light coat that dries fast, no anchors, strands or slowdown
    Wet = 1,
    // shapes still push fluid
    Off = 2,
}
