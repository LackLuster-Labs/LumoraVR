// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Utility;

public enum ConstraintUp
{
    // world +Y
    World,
    // toward UpObject
    ObjectUp,
    // UpObject's own rotation applied to WorldUp
    ObjectRotationUp,
    // WorldUp as given, in world space
    Vector,
    // no up, the shortest turn that aims
    None,
}
