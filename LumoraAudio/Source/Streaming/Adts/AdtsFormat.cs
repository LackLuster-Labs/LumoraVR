// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;

namespace Lumora.Audio;

// raw AAC, ADTS frames. nothing in the shitty format says how much of the first block is encoder priming or of the
// last is padding
// so the clip is every decoded frame, priming included -xlinka
internal static class AdtsFormat
{
    // a raw AAC file of ADTS frames, the first at start past any ID3 tag
    public static ClipLayout? TryRead(ClipByteReader reader, long start, out string? error)
    {
        try
        {
            var index = AdtsFrameIndex.Build(reader, start, out error);
            if (index == null)
                return null;
            // a channel configuration of 0 leaves the layout to a program config element in the first block
            var first = index.First;
            Span<byte> block = stackalloc byte[Math.Max(0, first.FrameLength - first.HeaderBytes)];
            int got = reader.ReadAt(index.FirstOffset + first.HeaderBytes, block);
            var config = AacConfig.FromAdts(first.Profile, first.RateIndex, first.ChannelConfig, block[..got], out error);
            if (config == null)
                return null;
            return new AdtsLayout(config, index);
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or IndexOutOfRangeException or NotSupportedException)
        {
            error = "this AAC file is damaged and could not be read.";
            return null;
        }
    }
}
