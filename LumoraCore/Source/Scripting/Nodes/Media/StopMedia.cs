// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Media/Stop", Capability.WorldWrite, Description = "Stops the first video, sound or animation on the slot and winds it back to the start. Wire a player component in place of the slot to pick one.",
    Keywords = "audio, video, sound, music, animation, playback")]
public sealed class StopMedia : ActionNode
{
    public static void Run(ScriptContext ctx, Slot? slot) => ScriptMedia.Control(ctx, slot, static playable => playable.Stop());

    public static void Run(ScriptContext ctx, Component? slot) => ScriptMedia.Control(ctx, slot, static playable => playable.Stop());
}
