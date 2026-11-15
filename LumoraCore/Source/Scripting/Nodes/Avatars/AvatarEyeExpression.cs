// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Input;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Avatars/Face/Eye Tracking", Capability.UsersRead, Description = "One eye from a person's eye tracker: how wide, squeezed and frowning it is and the pupil size, 0 to 1. Zero, with tracked false, when no tracker is on.",
    Keywords = "eye tracking, widen, squint, squeeze, frown, pupil, dilation")]
public sealed class AvatarEyeExpression : ReadNode
{
    [return: Port("widen")]
    public static float Run(ScriptContext ctx, User? user, out float squeeze, out float frown, out float pupil, out bool tracked, Chirality side = Chirality.Left)
    {
        squeeze = frown = pupil = 0f;
        var eyes = ScriptFaceReads.EyeStream(ctx, user);
        tracked = eyes is { IsTracking: true };
        if (!tracked)
            return 0f;
        squeeze = System.Math.Clamp(eyes!.GetSqueeze(side), 0f, 1f);
        frown = System.Math.Clamp(eyes.GetFrown(side), 0f, 1f);
        pupil = System.Math.Clamp(eyes.Pupil, 0f, 1f);
        return System.Math.Clamp(eyes.GetWiden(side), 0f, 1f);
    }
}
