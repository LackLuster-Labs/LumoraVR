// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Avatars/Face/Eye Gaze", Capability.UsersRead, Description = "Where a person's avatar eyes look: a world direction, yaw (toward its left) and pitch (up) in degrees from its face, and the head or hand they rest on. Tracked is true while an eye tracker leads.",
    Keywords = "eye direction, look direction, looking at, eye tracking, gaze")]
public sealed class AvatarEyeGaze : ReadNode
{
    [return: Port("direction")]
    public static float3 Run(ScriptContext ctx, User? user, out float yaw, out float pitch, out Slot? lookingAt, out bool tracked)
    {
        yaw = 0f;
        pitch = 0f;
        lookingAt = null;
        tracked = false;
        if (ScriptFaceReads.Gaze(ScriptFaceReads.WornAvatar(ctx, user)) is not { } gaze)
            return float3.Zero;
        const float Degrees = 180f / System.MathF.PI;
        yaw = gaze.GazeYaw * Degrees;
        pitch = gaze.GazePitch * Degrees;
        tracked = gaze.GazeTracked;
        lookingAt = ScriptReads.Visible(ctx, gaze.LookingAt) ? gaze.LookingAt : null;
        return gaze.GazeDirection;
    }
}
