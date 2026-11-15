// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Media/Toggle Playback", Capability.WorldWrite, Description = "Holds the first player on the slot where it is if it is running, and otherwise sets it going from where it was held; a finished clip starts over. Wire a player component in place of the slot to pick one. Retired: Playback State's playing into If, then Pause or Resume.",
    Hidden = true)]
public sealed class ToggleMedia : ActionNode
{
    public static void Run(ScriptContext ctx, Slot? slot) => ScriptMedia.Control(ctx, slot, Toggle);

    public static void Run(ScriptContext ctx, Component? slot) => ScriptMedia.Control(ctx, slot, Toggle);

    private static void Toggle(Lumora.Core.Media.IPlayable playable)
    {
        if (playable.IsPlaying)
            playable.Pause();
        else
            playable.Resume();
    }
}
