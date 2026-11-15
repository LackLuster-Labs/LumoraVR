// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Media/Seek Fraction", Capability.WorldWrite, Description = "Moves the first player on the slot to a fraction of its length, 0 the start and 1 the end, playing or not. Wire a player component in place of the slot to pick one. Retired: multiply Playback State's length by the fraction and feed that to Seek.",
    Hidden = true)]
public sealed class SeekMediaFraction : ActionNode
{
    public static void Run(ScriptContext ctx, Slot? slot, float fraction)
    {
        if (!float.IsFinite(fraction))
            throw new ArgumentException("fraction is not a finite number");
        ScriptMedia.ControlFound(ctx, ScriptMedia.Find(ctx, slot), playable => Seek(ctx, playable, fraction));
    }

    public static void Run(ScriptContext ctx, Component? slot, float fraction)
    {
        if (!float.IsFinite(fraction))
            throw new ArgumentException("fraction is not a finite number");
        ScriptMedia.ControlFound(ctx, ScriptMedia.Find(ctx, slot), playable => Seek(ctx, playable, fraction));
    }

    private static void Seek(ScriptContext ctx, Lumora.Core.Media.IPlayable playable, float fraction)
    {
        float length = ScriptPlayback.Length(playable);
        if (length > 0f)
            playable.Position = ScriptPlayback.Settle(playable, fraction * length);
        else
            ctx.Fail("the length is not known yet");
    }
}
