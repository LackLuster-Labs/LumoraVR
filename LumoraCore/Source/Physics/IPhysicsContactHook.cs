// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.Collections.Generic;
using Lumora.Core.Components;
using Lumora.Core.Math;

namespace Lumora.Core.Physics;

public interface IPhysicsContactHook
{
    // same push-out as IPhysicsQueryHook.ResolveSphere plus the slot of the solid it hit
    bool ResolveSphere(in float3 center, float radius, IReadOnlyList<Slot>? exclude, out float3 correctedCenter, out float3 normal, out Slot? met);

    bool TryGetMotion(RigidBody body, out RigidBodyMotion motion);

    // linear impulse in newton seconds, angular in newton metre seconds about the centre of mass, applied at once and
    // wakes the body
    void ApplyImpulse(RigidBody body, in float3 linear, in float3 angular);

    // sleeps a locally simulated body in place, the physics engine cant bloody tell a body held up by a soft body is at rest
    void Settle(RigidBody body);
}
