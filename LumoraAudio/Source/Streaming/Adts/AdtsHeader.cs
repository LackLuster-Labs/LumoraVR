// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Audio;

// the seven fixed + variable header bytes of an ADTS frame, ISO/IEC 13818-7 and 14496-3 1.A.2.2
// with protection on a check word follows, and a multi-block frame first lists where its later blocks start
internal readonly struct AdtsHeader
{
    public const int Length = 7;

    private readonly ulong _bits;

    private AdtsHeader(ulong bits)
    {
        _bits = bits;
    }

    public bool Protected => ((_bits >> 40) & 1) == 0;
    public int Profile => (int)((_bits >> 38) & 3);
    public int RateIndex => (int)((_bits >> 34) & 0xF);
    public int ChannelConfig => (int)((_bits >> 30) & 7);
    public int FrameLength => (int)((_bits >> 13) & 0x1FFF);
    public int Blocks => (int)(_bits & 3) + 1;

    // the profile, rate and channel fields, which stay the same for a whole stream
    public int Fixed => Profile << 7 | RateIndex << 3 | ChannelConfig;

    // header, block positions and check word, so where the first block starts
    public int HeaderBytes => Length + (Protected ? 2 * (Blocks - 1) + 2 : 0);

    public static bool TryParse(ReadOnlySpan<byte> head, out AdtsHeader header)
    {
        header = default;
        if (head.Length < Length || head[0] != 0xFF || (head[1] & 0xF6) != 0xF0)
            return false;
        ulong bits = 0;
        for (int i = 0; i < Length; i++)
            bits = bits << 8 | head[i];
        header = new AdtsHeader(bits);
        return header.RateIndex < 13 && header.FrameLength > header.HeaderBytes;
    }
}
