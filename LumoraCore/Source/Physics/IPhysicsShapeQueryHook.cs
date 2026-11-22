// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Components;
using Lumora.Core.Math;

namespace Lumora.Core.Physics;

public interface IPhysicsShapeQueryHook
{
    // moving solids only so held, kinematic or rigid. no statics, triggers or people
    int OverlapMoving(Collider collider, List<Slot> results);

    bool OverlapsCapsule(Collider collider, in float3 bottom, in float3 top, float radius);
}
