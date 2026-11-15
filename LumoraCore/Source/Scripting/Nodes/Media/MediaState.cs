// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("Media/Playback State", Capability.WorldRead, Description = "Reads a player's playing state, looping, position, duration and playback speed. Position and length are in seconds, the length -1 for a live stream or no clip at all, and exact is the same length in double precision. Wire a player component in place of the slot to pick one.",
    Keywords = "playing, paused, progress, position fraction, playback position, current time, playhead, duration, clip length")]
[FormerName("MediaPlaying")]
[FormerName("MediaPosition", Ports = "seconds=position")]
[FormerName("MediaLength", Ports = "seconds=length")]
public sealed class MediaState : ReadNode
{
    [return: Port("playing")]
    public static bool Run(ScriptContext ctx, Slot? slot, out bool loop, out float position, out float fraction, out float length,
        out float speed, out double exact)
        => Of(ScriptMedia.Find(ctx, slot), out loop, out position, out fraction, out length, out speed, out exact);

    [return: Port("playing")]
    public static bool Run(ScriptContext ctx, Component? slot, out bool loop, out float position, out float fraction, out float length,
        out float speed, out double exact)
        => Of(ScriptMedia.Find(ctx, slot), out loop, out position, out fraction, out length, out speed, out exact);

    private static bool Of(Lumora.Core.Media.IPlayable? playable, out bool loop, out float position, out float fraction, out float length,
        out float speed, out double exact)
    {
        loop = false;
        position = 0f;
        fraction = -1f;
        length = -1f;
        speed = 0f;
        exact = -1.0;
        if (playable == null)
            return false;
        loop = playable.Loop;
        position = float.IsFinite(playable.Position) ? playable.Position : 0f;
        speed = float.IsFinite(playable.Speed) ? playable.Speed : 0f;
        // same rule as ScriptPlayback.Length, read once -xlinka
        double clip = playable.ClipLength;
        if (double.IsFinite(clip) && clip > 0.0)
            exact = clip;
        length = (float)exact;
        if (length > 0f)
            fraction = position / length;
        return playable.IsPlaying;
    }
}
