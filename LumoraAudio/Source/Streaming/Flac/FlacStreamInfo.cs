// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Audio;

// STREAMINFO per RFC 9639 8.2. sizes are what the encoder claims about the frames, 0 if it didnt know
// total is 0 when it was never written back
internal readonly struct FlacStreamInfo
{
    public const int Length = 34;

    public readonly int MinBlock;
    public readonly int MaxBlock;
    public readonly int MinFrameBytes;
    public readonly int MaxFrameBytes;
    public readonly int SampleRate;
    public readonly int Channels;
    public readonly int Bits;
    public readonly long TotalSamples;

    public FlacStreamInfo(int minBlock, int maxBlock, int minFrameBytes, int maxFrameBytes, int sampleRate, int channels, int bits,
        long totalSamples)
    {
        MinBlock = minBlock;
        MaxBlock = maxBlock;
        MinFrameBytes = minFrameBytes;
        MaxFrameBytes = maxFrameBytes;
        SampleRate = sampleRate;
        Channels = channels;
        Bits = bits;
        TotalSamples = totalSamples;
    }

    // the block's 34 bytes
    public static bool TryParse(ReadOnlySpan<byte> body, out FlacStreamInfo info)
    {
        info = default;
        if (body.Length < Length)
            return false;
        int minBlock = body[0] << 8 | body[1];
        int maxBlock = body[2] << 8 | body[3];
        int minFrame = body[4] << 16 | body[5] << 8 | body[6];
        int maxFrame = body[7] << 16 | body[8] << 8 | body[9];
        int rate = body[10] << 12 | body[11] << 4 | body[12] >> 4;
        int channels = ((body[12] >> 1) & 7) + 1;
        int bits = ((body[12] & 1) << 4 | body[13] >> 4) + 1;
        long total = (long)(body[13] & 0xF) << 32 | (long)body[14] << 24 | (long)body[15] << 16 | (long)body[16] << 8 | body[17];
        info = new FlacStreamInfo(minBlock, maxBlock, minFrame, maxFrame, rate, channels, bits, total);
        return true;
    }
}
