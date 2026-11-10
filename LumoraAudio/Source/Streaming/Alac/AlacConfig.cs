// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Audio;

// the 24 byte ALAC specific config from an MP4 sample entry, plus where each decoded channel goes
// packet channels come in ALAC's own order for the count, centre first past stereo, Order maps each to its
// AudioSpeaker bit position
internal sealed class AlacConfig
{
    public const int MaxFrameLength = 1 << 16;
    public const int MaxChannels = 8;

    // speaker per position in the format's order, for 1 to 8 channels
    private static readonly AudioSpeaker[][] Layouts =
    {
        new[] { AudioSpeaker.FrontCenter },
        new[] { AudioSpeaker.FrontLeft, AudioSpeaker.FrontRight },
        new[] { AudioSpeaker.FrontCenter, AudioSpeaker.FrontLeft, AudioSpeaker.FrontRight },
        new[] { AudioSpeaker.FrontCenter, AudioSpeaker.FrontLeft, AudioSpeaker.FrontRight, AudioSpeaker.BackCenter },
        new[] { AudioSpeaker.FrontCenter, AudioSpeaker.FrontLeft, AudioSpeaker.FrontRight, AudioSpeaker.BackLeft, AudioSpeaker.BackRight },
        new[]
        {
            AudioSpeaker.FrontCenter, AudioSpeaker.FrontLeft, AudioSpeaker.FrontRight, AudioSpeaker.BackLeft, AudioSpeaker.BackRight,
            AudioSpeaker.LowFrequency,
        },
        new[]
        {
            AudioSpeaker.FrontCenter, AudioSpeaker.FrontLeft, AudioSpeaker.FrontRight, AudioSpeaker.SideLeft, AudioSpeaker.SideRight,
            AudioSpeaker.BackCenter, AudioSpeaker.LowFrequency,
        },
        new[]
        {
            AudioSpeaker.FrontCenter, AudioSpeaker.FrontLeftOfCenter, AudioSpeaker.FrontRightOfCenter, AudioSpeaker.FrontLeft,
            AudioSpeaker.FrontRight, AudioSpeaker.BackLeft, AudioSpeaker.BackRight, AudioSpeaker.LowFrequency,
        },
    };

    private AlacConfig(int frameLength, int bitDepth, int historyMult, int initialHistory, int riceLimit, int channels, int sampleRate)
    {
        FrameLength = frameLength;
        BitDepth = bitDepth;
        HistoryMult = historyMult;
        InitialHistory = initialHistory;
        RiceLimit = riceLimit;
        Channels = channels;
        SampleRate = sampleRate;

        var layout = Layouts[channels - 1];
        uint mask = 0;
        foreach (var speaker in layout)
            mask |= (uint)speaker;
        Order = new int[channels];
        for (int i = 0; i < channels; i++)
        {
            int below = 0;
            foreach (var speaker in layout)
            {
                if ((uint)speaker < (uint)layout[i])
                    below++;
            }
            Order[i] = below;
        }
        ChannelMask = mask == Usual(channels) ? 0 : mask;
    }

    // frames a packet holds, only a streams last packet holds fewer and says how many
    public int FrameLength { get; }

    public int BitDepth { get; }
    public int HistoryMult { get; }
    public int InitialHistory { get; }
    public int RiceLimit { get; }
    public int Channels { get; }
    public int SampleRate { get; }

    // AudioSpeaker bits of the output, 0 for the usual ones for the count
    public uint ChannelMask { get; }

    // output channel of each channel in packet order
    public int[] Order { get; }

    public static AlacConfig? TryParse(ReadOnlySpan<byte> config, out string? error)
    {
        error = null;
        if (config.Length < 24)
        {
            error = "this ALAC sound's setup is cut short.";
            return null;
        }
        int frameLength = (int)Be32(config);
        int compatible = config[4];
        int bitDepth = config[5];
        int historyMult = config[6];
        int initialHistory = config[7];
        int riceLimit = config[8];
        int channels = config[9];
        int sampleRate = (int)Math.Min(Be32(config[20..]), int.MaxValue);
        if (compatible != 0)
        {
            error = $"this ALAC sound is of a later version ({compatible}), which can't be read here.";
            return null;
        }
        if (bitDepth != 16 && bitDepth != 20 && bitDepth != 24 && bitDepth != 32)
        {
            error = $"this ALAC sound is {bitDepth} bit, and only 16, 20, 24 and 32 bit can be read.";
            return null;
        }
        if (channels < 1 || channels > MaxChannels)
        {
            error = $"this ALAC sound has {channels} channels, and 1 to 8 can be read.";
            return null;
        }
        if (frameLength < 1 || frameLength > MaxFrameLength || riceLimit < 1 || riceLimit > 31 || sampleRate <= 0 || sampleRate > 768000)
        {
            error = "this ALAC sound's setup is damaged.";
            return null;
        }
        return new AlacConfig(frameLength, bitDepth, historyMult, initialHistory, riceLimit, channels, sampleRate);
    }

    private static uint Usual(int channels) => channels switch
    {
        1 => 0x4,
        2 => 0x3,
        3 => 0x7,
        4 => 0x33,
        5 => 0x37,
        6 => 0x3F,
        7 => 0x70F,
        _ => 0x63F,
    };

    private static uint Be32(ReadOnlySpan<byte> b) => (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]);
}
