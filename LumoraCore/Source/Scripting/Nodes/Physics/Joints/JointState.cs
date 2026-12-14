// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components;
using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// read from where the bodies are, so every machine gets the same answer as the poses arrive - xlinka
[Node("Physics/Joints/Joint State", Capability.WorldRead, Description = "How far a joint has moved from the pose it was connected in. Angle is degrees about its axis, counter-clockwise looking down it. Position is metres along the axis, or a distance joint's length. Offset and turn are the whole move, in the connected frame.",
    Keywords = "hinge angle, slider position, door angle, rope length, joint position")]
public sealed class JointState : ReadNode
{
    [return: Port("angle")]
    public static float Run(ScriptContext ctx, Component? joint, out float position, out float3 offset, out floatQ turn)
    {
        position = 0f;
        offset = float3.Zero;
        turn = floatQ.Identity;
        if (ScriptJoints.Joint(ctx, joint) is not { } found)
            return 0f;
        found.Relative(out offset, out turn);
        position = found is DistanceJoint distance ? distance.Length : offset.y;
        return PhysicsJoint.TwistDegrees(turn);
    }
}
