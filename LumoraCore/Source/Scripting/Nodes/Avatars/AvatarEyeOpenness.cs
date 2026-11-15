// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Input;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Avatars/Face/Eye Openness", Capability.UsersRead, Description = "How open each of a person's eyes is, 1 open to 0 shut, as their avatar shows it: blinks, eye tracking and a headset taken off included. Tracked is true while an eye tracker drives them.",
    Keywords = "blink, eyelids, eyes closed, eyes open, eye tracking, wink")]
public sealed class AvatarEyeOpenness : ReadNode
{
    [return: Port("left")]
    public static float Run(ScriptContext ctx, User? user, out float right, out bool tracked)
    {
        var eyes = ScriptFaceReads.EyeStream(ctx, user);
        tracked = eyes is { IsTracking: true };
        if (ScriptFaceReads.Lids(ScriptFaceReads.WornAvatar(ctx, user)) is { } lids)
        {
            right = 1f - lids.RightShut;
            return 1f - lids.LeftShut;
        }
        if (tracked)
        {
            right = System.Math.Clamp(eyes!.GetOpenness(Chirality.Right), 0f, 1f);
            return System.Math.Clamp(eyes.GetOpenness(Chirality.Left), 0f, 1f);
        }
        right = ScriptReads.Visible(ctx, user) ? 1f : 0f;
        return right;
    }
}
