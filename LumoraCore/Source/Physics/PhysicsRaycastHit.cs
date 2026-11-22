// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Physics;

public struct PhysicsRaycastHit
{
    // null if unresolved
    public Slot? Slot;

    public float3 Point;

    public float3 Normal;

    public float Distance;
}
