// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Components;

internal static class FallRespawn
{
    // metres in the world's own space
    public const float FallHeight = -250f;

    // along the worlds down, one plane for every user. a turned pull (wall walk) is still judged against the world
    // floor so falling sideways never puts anyone under it
    // a world with a deeper spawn keeps the same drop below its spawn or it would respawn users there forever -xlinka
    public static bool IsBelow(World world, in float3 position, in float3 spawn)
    {
        var root = world.RootSlot;
        float y = root != null ? root.GlobalPointToLocal(position).y : position.y;
        float spawnY = root != null ? root.GlobalPointToLocal(spawn).y : spawn.y;
        return y < System.MathF.Min(FallHeight, spawnY + FallHeight);
    }

    // no spawn depth ever lifts the line above FallHeight, so anything over it is never below
    public static bool MightBeBelow(World world, in float3 position)
    {
        var root = world.RootSlot;
        float y = root != null ? root.GlobalPointToLocal(position).y : position.y;
        return y < FallHeight;
    }

    // where a user joining now would stand, spawn area pick else the spawns own position else the origin. same choice
    // the user spawn makes building a body
    public static float3 SpawnPoint(World world)
    {
        var root = world.RootSlot;
        if (root == null)
            return float3.Zero;
        var spawn = root.GetComponentInChildren<SimpleUserSpawn>();
        var area = spawn?.Slot.GetComponent<CommonSpawnArea>() ?? root.GetComponentInChildren<CommonSpawnArea>();
        if (area != null && area.CanSpawnUser())
            return area.PickSpawnPoint();
        if (spawn?.Slot != null)
            return root.LocalPointToGlobal(spawn.Slot.LocalPosition.Value);
        return root.GlobalPosition;
    }

    // position only, size and facing stay as they are
    public static void PutBack(UserRoot root, CharacterController? body, in float3 at)
    {
        if (body != null)
        {
            body.Teleport(at);
            body.SetBodyVelocity(float3.Zero);
        }
        else if (root.Slot != null)
        {
            root.Slot.GlobalPosition = at;
        }
        LocalRespawn.Tell(root.World, root.ActiveUser, newBody: false);
    }
}
