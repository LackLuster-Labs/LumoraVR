// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Rig;

public enum LimbBend
{
    // the bend the limb has before solving
    Current,
    // turns with the goal targets rotation
    Target,
    // turns with the first bones parent
    Parent,
    // left as stored, the arm specific mode is not carried
    Arm,
    // toward the BendGoal slot
    Goal,
}
