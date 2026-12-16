// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Interaction;

public enum GrabMotion
{
    // parented to the hand, goes through walls and ignores its joints
    MoveFreely,

    // its rigid body stays in the world and the hand pulls on it
    UsePhysics,
}
