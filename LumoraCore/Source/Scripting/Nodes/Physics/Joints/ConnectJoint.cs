// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// the target is the rigid body at or above the slot, nothing wired links to the world - xlinka
[Node("Physics/Joints/Connect Joint", Capability.Physics, Description = "Links a joint to the rigid body the slot is part of, or to the world with no slot, and takes the bodies as they are now as the pose it holds.",
    Keywords = "attach joint, link bodies, joint target, connect bodies")]
public sealed class ConnectJoint : ActionNode
{
    public static void Run(ScriptContext ctx, Component? joint, Slot? to)
    {
        if (ScriptJoints.Joint(ctx, joint) is not { } found)
            return;
        RigidBody? body = null;
        if (to != null)
        {
            if (!ScriptReads.Reached(ctx, to, "slot"))
                return;
            body = RigidBody.Above(to);
            if (body == null)
            {
                ctx.Fail($"{ScriptReads.Named(to)} is not part of a rigid body");
                return;
            }
            if (ReferenceEquals(body, found.Body))
            {
                ctx.Fail("a joint cannot link its own body to itself");
                return;
            }
        }
        ScriptJoints.Check(ctx, found.ConnectedBody, found.ConnectedAnchor, found.ConnectedRotation);
        if (found is DistanceJoint distance)
            ScriptJoints.Check(ctx, distance.MaxDistance);
        if (ReferenceEquals(found.ConnectedBody.Target, body))
            found.Connect();
        else
            found.ConnectedBody.Target = body!;
    }
}
