// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components;
using Lumora.Core.Networking.Sync;

namespace Lumora.Core.Scripting;

// joint nodes take any component and turn down what isnt a joint. writes are checked together first so a refused field
// leaves the joint as it was instead of half set - xlinka
internal static class ScriptJoints
{
    public static PhysicsJoint? Joint(ScriptContext ctx, Component? joint)
    {
        if (!ScriptReads.Reached(ctx, joint, "joint"))
            return null;
        if (joint is PhysicsJoint found)
            return found;
        ctx.Fail($"{ScriptReads.Named(joint)} is not a physics joint");
        return null;
    }

    public static int Index(SlotAxis axis) => axis switch
    {
        SlotAxis.Right or SlotAxis.Left => 0,
        SlotAxis.Up or SlotAxis.Down => 1,
        _ => 2,
    };

    public static bool Backwards(SlotAxis axis) => axis is SlotAxis.Left or SlotAxis.Down or SlotAxis.Backward;

    public static bool Finite(ScriptContext ctx, float value, string name)
    {
        if (float.IsFinite(value))
            return true;
        ctx.Fail($"{name} is not a number");
        return false;
    }

    public static void Check(ScriptContext ctx, params SyncElement[] fields)
    {
        foreach (var field in fields)
            ScriptWrites.Check(ctx, field);
    }

    public static float Lane(Lumora.Core.Math.float3 value, int index) => index == 0 ? value.x : index == 1 ? value.y : value.z;

    public static Lumora.Core.Math.float3 WithLane(Lumora.Core.Math.float3 value, int index, float lane)
    {
        if (index == 0)
            value.x = lane;
        else if (index == 1)
            value.y = lane;
        else
            value.z = lane;
        return value;
    }
}
