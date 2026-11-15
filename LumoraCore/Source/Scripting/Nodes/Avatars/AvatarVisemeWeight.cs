// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Avatar;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Avatars/Face/Viseme Weight", Capability.UsersRead, Description = "How much a person's voice makes one mouth shape right now, 0 to 1, and how loud they are, from the avatar they wear. Zero when they are quiet or wear none.",
    Keywords = "lip sync, lipsync, mouth, talking, speaking, voice level, visemes")]
public sealed class AvatarVisemeWeight : ReadNode
{
    [return: Port("weight")]
    public static float Run(ScriptContext ctx, User? user, out float level, Viseme viseme = Viseme.AA)
    {
        level = 0f;
        if (ScriptFaceReads.Voice(ScriptFaceReads.WornAvatar(ctx, user)) is not { } voice || viseme >= Viseme.COUNT || viseme < 0)
            return 0f;
        level = voice.Level;
        return voice[viseme];
    }
}
