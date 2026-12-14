// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components;
using Lumora.Core.Components.Audio;
using Lumora.Core.Components.Media;
using Lumora.Core.Media;

namespace Lumora.Core.Scripting;

internal static class ScriptPlayback
{
    public static void SetLoop(ScriptContext ctx, IPlayable playable, bool loop)
    {
        if (ClipOf(playable) is { } clip)
        {
            if (clip.Loop.Value != loop)
                ScriptWrites.Write(ctx, clip.Loop, loop);
            else
                ScriptWrites.Check(ctx, clip.Loop);
            return;
        }
        ScriptMedia.ControlFound(ctx, playable, player =>
        {
            if (player.Loop != loop)
                player.Loop = loop;
        });
    }

    public static void SetSpeed(ScriptContext ctx, IPlayable playable, float speed)
    {
        if (!float.IsFinite(speed))
            throw new ArgumentException("speed is not a finite number");
        if (ClipOf(playable) is { } clip)
        {
            if (clip.Speed.Value != speed)
                ScriptWrites.Write(ctx, clip.Speed, speed);
            else
                ScriptWrites.Check(ctx, clip.Speed);
            return;
        }
        ScriptMedia.ControlFound(ctx, playable, player =>
        {
            if (player.Speed != speed)
                player.Speed = speed;
        });
    }

    // seconds, -1 while unknown, live streams included
    public static float Length(IPlayable playable)
    {
        double length = playable.ClipLength;
        return double.IsFinite(length) && length > 0.0 ? (float)length : -1f;
    }

    public static float Settle(IPlayable playable, float position)
    {
        if (playable.Loop)
            return position;
        float length = Length(playable);
        if (position < 0f)
            return 0f;
        return length > 0f && position > length ? length : position;
    }

    private static AudioClipPlayer? ClipOf(IPlayable playable) => playable switch
    {
        AudioClipPlayer clip => clip,
        AudioPlayer player => player.Transport,
        _ => null,
    };
}
