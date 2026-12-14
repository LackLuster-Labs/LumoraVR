// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Audio;

// opus identification header, RFC 7845 section 5.1
internal sealed class OpusHead
{
    private OpusHead(int channels, int preSkip, int gain, int family, int streams, int coupled, byte[] mapping)
    {
        Channels = channels;
        PreSkip = preSkip;
        Gain = gain;
        Family = family;
        Streams = streams;
        Coupled = coupled;
        Mapping = mapping;
    }

    public int Channels { get; }

    // decoded samples at 48 kHz before the real audio starts
    public int PreSkip { get; }

    // dB in Q7.8, applied to everything decoded
    public int Gain { get; }

    // 0 = mono or stereo, 1 = one to eight channels in Vorbis order, 255 and any other but 3 = channels as stored
    public int Family { get; }

    public int Streams { get; }
    public int Coupled { get; }

    // output channel c comes from decoded channel Mapping[c] of the streams, 255 for a silent one
    public byte[] Mapping { get; }

    public float GainScale => Gain == 0 ? 1f : MathF.Pow(10f, Gain / (20f * 256f));

    // the header packet of an Ogg Opus stream, fields little endian
    public static OpusHead? TryParse(ReadOnlySpan<byte> packet, out string? error)
    {
        if (packet.Length < 19 || !packet[..8].SequenceEqual("OpusHead"u8))
        {
            error = "this Opus file's header could not be read.";
            return null;
        }
        // major version past 0, byte > 15, changes the header in unknown ways, RFC 7845 section 5.1
        if (packet[8] > 15)
        {
            error = $"this Opus file is of version {packet[8]}, which can't be read here.";
            return null;
        }
        // bytes 12-15 are the original input rate, ignored, the decoder always outputs 48 kHz
        return Read(packet[9], packet[10] | packet[11] << 8, (short)(packet[16] | packet[17] << 8), packet[18], packet[19..], out error);
    }

    // Opus specific box body from an ISO BMFF sample entry, same fields but big endian, version 0
    public static OpusHead? TryParseBox(ReadOnlySpan<byte> box, out string? error)
    {
        if (box.Length < 11 || box[0] != 0)
        {
            error = "this file's Opus settings could not be read.";
            return null;
        }
        return Read(box[1], box[2] << 8 | box[3], (short)(box[8] << 8 | box[9]), box[10], box[11..], out error);
    }

    private static OpusHead? Read(int channels, int preSkip, int gain, int family, ReadOnlySpan<byte> table, out string? error)
    {
        error = null;
        if (channels == 0)
        {
            error = "this Opus file says it has no channels.";
            return null;
        }
        if (family == 0)
        {
            if (channels > 2)
            {
                error = $"this Opus file claims {channels} channels without saying where they go.";
                return null;
            }
            return new OpusHead(channels, preSkip, gain, 0, 1, channels - 1, channels == 1 ? new byte[] { 0 } : new byte[] { 0, 1 });
        }
        // family 3 = ambisonics with a mixing matrix not a mapping table, RFC 8486. read as a table its garbage
        if (family == 3)
        {
            error = "this Opus file holds ambisonic sound with a mixing matrix, which can't be played here.";
            return null;
        }
        if (family == 1 && channels > 8)
        {
            error = $"this Opus file claims {channels} channels in a layout that has at most 8.";
            return null;
        }
        if (table.Length < 2 + channels)
        {
            error = "this Opus file's channel table is cut short.";
            return null;
        }
        int streams = table[0];
        int coupled = table[1];
        if (streams == 0 || coupled > streams || streams + coupled > 255)
        {
            error = "this Opus file's channel table makes no sense.";
            return null;
        }
        var mapping = table.Slice(2, channels).ToArray();
        for (int c = 0; c < channels; c++)
        {
            if (mapping[c] != 255 && mapping[c] >= streams + coupled)
            {
                error = "this Opus file maps a channel to a stream it does not have.";
                return null;
            }
        }
        // every family past 1 but 3 is read the way 255 is, RFC 7845 section 5.1.1.4
        return new OpusHead(channels, preSkip, gain, family == 1 ? 1 : 255, streams, coupled, mapping);
    }
}
