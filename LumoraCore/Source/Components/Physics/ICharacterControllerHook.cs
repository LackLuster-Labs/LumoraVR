// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Components;

public interface ICharacterControllerHook : IHook
{
    void AddColliderShape(Collider collider);
    void RemoveColliderShape(Collider collider);
    // once per render frame, rebase the body from the root, simulate, write the physics delta back to the root
    void Simulate(float delta);
    void SetMovementDirection(float3 direction);
    void RequestJump();
    void SetCrouching(bool crouching);
    // pauses gravity and collision while a non-physical locomotion like noclip moves the rig, zeroes velocity when disabled
    void SetSimulationEnabled(bool enabled);
    void Teleport(float3 position);
    bool IsOnFloor();
    // body velocity, world space m/s, what the next step starts from. after a set, gravity, ground and walking act on
    // the new value
    float3 Velocity => float3.Zero;
    void SetVelocity(float3 velocity) { }
}
