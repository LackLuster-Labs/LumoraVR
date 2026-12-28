// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Input.Actions;

// headset stick locomotion role. forward/back walks on every role but TurnOnly, which gives it to fly,
// and TurnOnlyNoUpDown where it does nothing
// sideways is what tells the rest apart
public enum StickRole
{
    WalkAndStrafe,
    WalkAndTurn,
    TurnOnly,
    TurnOnlyNoUpDown,
    WalkOnly,
    // the stick's bindings match none of the roles
    Custom,
}
