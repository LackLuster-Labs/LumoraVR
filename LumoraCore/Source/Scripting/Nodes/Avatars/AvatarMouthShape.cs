// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Input;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Avatars/Face/Mouth Tracking", Capability.UsersRead, Description = "One mouth shape from a person's face tracker, 0 to 1. Zero, with tracked false, when no tracker is on.",
    Keywords = "face tracking, lip tracking, mouth tracking, jaw open, smile, tongue")]
public sealed class AvatarMouthShape : ReadNode
{
    [return: Port("weight")]
    public static float Run(ScriptContext ctx, User? user, out bool tracked, MouthShape shape = MouthShape.JawOpen)
    {
        var mouth = ScriptFaceReads.MouthStream(ctx, user);
        tracked = mouth is { IsTracking: true };
        return tracked ? System.Math.Clamp(mouth!.GetWeight(shape), 0f, 1f) : 0f;
    }
}
