// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Utility;

public enum ConstraintKind
{
    // position and rotation as if the slot were a child of each source at that sources offset
    Parent,
    Position,
    Rotation,
    Scale,
    // turns AimAxis toward the sources, keeps UpAxis toward the up UpMode picks
    Aim,
    // Aim with +Z forward and +Y up, plus a roll about the forward axis
    LookAt,
}
