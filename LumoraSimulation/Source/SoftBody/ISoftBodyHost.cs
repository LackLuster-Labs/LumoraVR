// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Simulation.SoftBody;

public interface ISoftBodySpace
{
    float3 LocalPointToGlobal(in float3 local);

    float3 GlobalPointToLocal(in float3 global);
}

// per free particle per step after constraints. push direction doubles as friction normal, move to the surface
// index = solvers own, matches build vertex order so hosts can keep per particle contact state across steps -xlinka
public interface ISoftBodyCollisionHandler
{
    bool ResolveParticle(int index, ref float3 position, float radius);

    // right after a ResolveParticle that pushed. body number valid for Push till the frames pushes are handed on
    // false for the world, a body another machine simulates, or a held body
    bool MovableContact(int index, in float3 point, in float3 normal, out float3 surfaceVelocity, out float inverseMass, out bool resting, out int body);

    // impulse in N*s at a point on a body MovableContact returned
    void Push(int body, in float3 impulse, in float3 point);
}
