// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

// turning loop off past the end holds at the last seen position, no jump to the end
[Node("Media/Set Loop", Capability.WorldWrite, Description = "Makes the first player on the slot loop, or stop looping, playing or not. Wire a player component in place of the slot to pick one.")]
public sealed class SetMediaLoop : ActionNode
{
    public static void Run(ScriptContext ctx, Slot? slot, bool loop)
    {
        if (ScriptMedia.Find(ctx, slot) is { } playable)
            ScriptPlayback.SetLoop(ctx, playable, loop);
    }

    public static void Run(ScriptContext ctx, Component? slot, bool loop)
    {
        if (ScriptMedia.Find(ctx, slot) is { } playable)
            ScriptPlayback.SetLoop(ctx, playable, loop);
    }
}
