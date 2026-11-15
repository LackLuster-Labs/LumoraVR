// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Media/Follow Playback", Capability.WorldWrite, Description = "Keeps playback matched to the requested position, speed, looping and playing state when called repeatedly. Wire a player component in place of the slot to pick one.")]
public sealed class FollowPlayback : ActionNode
{
    [return: Port("moved")]
    public static bool Run(ScriptContext ctx, Slot? slot, bool playing, float position, bool loop = false, float speed = 1f,
        float tolerance = 0.1f)
    {
        if (!float.IsFinite(position) || !float.IsFinite(speed) || !float.IsFinite(tolerance))
            throw new ArgumentException("position, speed and tolerance have to be finite numbers");
        return ScriptMedia.Find(ctx, slot) is { } playable && Follow(ctx, playable, playing, position, loop, speed, tolerance);
    }

    [return: Port("moved")]
    public static bool Run(ScriptContext ctx, Component? slot, bool playing, float position, bool loop = false, float speed = 1f,
        float tolerance = 0.1f)
    {
        if (!float.IsFinite(position) || !float.IsFinite(speed) || !float.IsFinite(tolerance))
            throw new ArgumentException("position, speed and tolerance have to be finite numbers");
        return ScriptMedia.Find(ctx, slot) is { } playable && Follow(ctx, playable, playing, position, loop, speed, tolerance);
    }

    private static bool Follow(ScriptContext ctx, Lumora.Core.Media.IPlayable playable, bool playing, float position, bool loop, float speed,
        float tolerance)
    {
        ScriptPlayback.SetLoop(ctx, playable, loop);
        ScriptPlayback.SetSpeed(ctx, playable, speed);

        bool moved = false;
        ScriptMedia.ControlFound(ctx, playable, player =>
        {
            float length = ScriptPlayback.Length(player);
            float target = ScriptPlayback.Settle(player, position);
            bool atEnd = !loop && length > 0f && target >= length;
            bool run = playing && !atEnd;
            if (player.IsPlaying != run)
            {
                if (run)
                    player.Resume();
                else
                    player.Pause();
            }

            float distance = MathF.Abs(player.Position - target);
            if (loop && length > 0f)
            {
                target %= length;
                if (target < 0f)
                    target += length;
                distance = MathF.Abs(player.Position - target);
                distance = MathF.Min(distance, length - distance);
            }
            if (distance > MathF.Max(tolerance, 0f))
            {
                player.Position = target;
                moved = true;
            }
        });
        return moved;
    }
}
