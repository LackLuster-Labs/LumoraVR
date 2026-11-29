// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Rig;

public enum GroundQuality
{
    // one ray at the predicted foot
    Fastest,
    // heel, toe and side rays, the foot sits on their plane
    Simple,
    // heel ray plus a swept probe ahead of the foot
    Best,
}
