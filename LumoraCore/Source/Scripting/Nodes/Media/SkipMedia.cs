// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// past either end a looping player wraps, any other stops at that end. non-finite time is a fault
[Node("Media/Skip", Capability.WorldWrite, Description = "Moves the first player on the slot seconds forward from where it is, or back for a negative number, playing or not. Wire a player component in place of the slot to pick one. Retired: add the seconds to Playback State's position and feed that to Seek.",
    Hidden = true)]
public sealed class SkipMedia : ActionNode
{
    public static void Run(ScriptContext ctx, Slot? slot, float seconds = 10f)
    {
        if (!float.IsFinite(seconds))
            throw new ArgumentException("seconds is not a finite number");
        ScriptMedia.Control(ctx, slot, playable => playable.Position = ScriptPlayback.Settle(playable, playable.Position + seconds));
    }

    public static void Run(ScriptContext ctx, Component? slot, float seconds = 10f)
    {
        if (!float.IsFinite(seconds))
            throw new ArgumentException("seconds is not a finite number");
        ScriptMedia.Control(ctx, slot, playable => playable.Position = ScriptPlayback.Settle(playable, playable.Position + seconds));
    }
}
