// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// retired, Finger Pose takes the user itself. kept so saved cards still run -xlinka
[Node("Avatars/Hand Pose Source", Capability.UsersRead, Hidden = true, Description = "The hand pose source a user's avatar publishes their finger data through. Retired: wire the user straight into Finger Pose instead.")]
public sealed class HandPoseSourceOf : ReadNode
{
    [return: Port("source")]
    public static Component? Run(ScriptContext ctx, User? user) => FingerPose.Find(ctx, user);
}
