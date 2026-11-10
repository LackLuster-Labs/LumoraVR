// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Audio;

// vorbis keeps the centre second, L C R then FL C FR RL RR LFE for 5.1, because of course it has to be different.
// every other file and device keeps it third with the sub fourth. clips get put in that usual order as they decode so
// a channel number means the same speaker whatever the file was -xlinka
internal static class VorbisChannelOrder
{
    // usual channel c is vorbis channel Map[count][c]
    private static readonly int[]?[] Map =
    {
        null,
        null,
        null,
        new[] { 0, 2, 1 },
        null,
        new[] { 0, 2, 1, 3, 4 },
        new[] { 0, 2, 1, 5, 3, 4 },
        new[] { 0, 2, 1, 6, 5, 3, 4 },
        new[] { 0, 2, 1, 7, 5, 6, 3, 4 },
    };

    public static void ToUsual(Span<float> interleaved, int channels)
    {
        if (channels <= 2 || channels >= Map.Length || Map[channels] is not { } map)
            return;
        Span<float> frame = stackalloc float[8];
        for (int at = 0; at + channels <= interleaved.Length; at += channels)
        {
            interleaved.Slice(at, channels).CopyTo(frame);
            for (int c = 0; c < channels; c++)
                interleaved[at + c] = frame[map[c]];
        }
    }
}
