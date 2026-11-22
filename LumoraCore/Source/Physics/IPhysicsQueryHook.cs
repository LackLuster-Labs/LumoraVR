// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Core.Physics;

public interface IPhysicsQueryHook
{
    // distance in meters. skip = slots whose colliders the ray ignores plus descendants, like the casters own avatar
    // so a ground probe doesnt hit itself. null or empty skips nothing
    bool Raycast(in float3 origin, in float3 direction, float maxDistance, bool hitTriggers, IReadOnlyList<Slot>? exclude, out PhysicsRaycastHit hit);

    bool SphereCast(in float3 origin, in float3 direction, float radius, float maxDistance, bool hitTriggers, out PhysicsRaycastHit hit);

    // size is full extents
    bool BoxCast(in float3 origin, in float3 size, in floatQ orientation, in float3 direction, float maxDistance, bool hitTriggers, out PhysicsRaycastHit hit);

    // height is full height
    bool CapsuleCast(in float3 origin, float radius, float height, in floatQ orientation, in float3 direction, float maxDistance, bool hitTriggers, out PhysicsRaycastHit hit);

    int OverlapSphere(in float3 origin, float radius, bool hitTriggers, List<Slot> results);

    // size is full extents
    int OverlapBox(in float3 origin, in float3 size, in floatQ orientation, bool hitTriggers, List<Slot> results);

    // resolves a STATIONARY overlap not a movement raycast so soft bodies rest on any collider shape without sinking through
    bool ResolveSphere(in float3 center, float radius, IReadOnlyList<Slot>? exclude, out float3 correctedCenter, out float3 normal);
}
