// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Audio;

// packet duration from the first one or two bytes, RFC 6716 section 3.1, no decode
internal static class OpusPacket
{
    // 120 ms at 48 kHz, the most one packet may hold, RFC 6716 section 3.2.5
    public const int MaxSamples = 5760;

    // samples per channel at 48 kHz, 0 for an empty or malformed packet which plays nothing and advances nothing
    public static int Samples(ReadOnlySpan<byte> packet)
        => packet.Length == 0 ? 0 : Samples(packet[0], packet.Length > 1 ? packet[1] : (byte)0, packet.Length);

    public static int Samples(byte toc, byte second, int length)
    {
        if (length < 1)
            return 0;
        int frames;
        switch (toc & 3)
        {
            case 0:
                frames = 1;
                break;
            case 1:
            case 2:
                frames = 2;
                break;
            default:
                if (length < 2)
                    return 0;
                frames = second & 0x3F;
                break;
        }
        int samples = frames * FrameSamples(toc >> 3);
        return samples <= MaxSamples ? samples : 0;
    }

    // the frame sizes of RFC 6716 table 2 at 48 kHz: SILK 10, 20, 40, 60 ms, hybrid 10, 20 ms, CELT 2.5, 5, 10, 20 ms
    private static int FrameSamples(int config)
    {
        if (config < 12)
        {
            return (config & 3) switch
            {
                0 => 480,
                1 => 960,
                2 => 1920,
                _ => 2880,
            };
        }
        if (config < 16)
            return (config & 1) == 0 ? 480 : 960;
        return 120 << (config & 3);
    }
}
