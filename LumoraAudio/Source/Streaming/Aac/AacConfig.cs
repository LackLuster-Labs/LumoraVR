// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Audio;

// from an MP4 decoder config or an ADTS header. only LC is decoded, SBR and parametric stereo are left out and the
// core plays at its own rate
// so a stream signalled with them sounds duller, and mono for parametric stereo
internal sealed class AacConfig
{
    private static readonly int[] Rates = { 96000, 88200, 64000, 48000, 44100, 32000, 24000, 22050, 16000, 12000, 11025, 8000, 7350 };

    private AacConfig(int objectType, int sampleRate, int rateIndex, AacLayout layout, int frameLength, bool sbr)
    {
        ObjectType = objectType;
        SampleRate = sampleRate;
        RateIndex = rateIndex;
        Layout = layout;
        Channels = layout.Channels;
        ChannelMask = layout.Mask;
        FrameLength = frameLength;
        Sbr = sbr;
    }

    // as signalled, 2 is low complexity, 5 and 29 put band replication over one, plus parametric stereo
    public int ObjectType { get; }

    // the rate the decoder hands out, the cores, since band replication isnt decoded
    public int SampleRate { get; }

    public int Channels { get; }

    // AudioSpeaker bits in output order, 0 for the usual ones for the count
    public uint ChannelMask { get; }

    // frames a block, 1024 or 960
    public int FrameLength { get; }

    // band replication signalled, the stream was meant to be heard at twice SampleRate
    public bool Sbr { get; }

    // which band tables the core uses, its sampling frequency index or the nearest one for an explicit rate
    internal int RateIndex { get; }

    internal AacLayout Layout { get; }

    public static AacConfig? TryParse(ReadOnlySpan<byte> audioSpecificConfig, out string? error)
    {
        var bits = new ClipBits(audioSpecificConfig);
        int objectType = ReadObjectType(ref bits);
        if (!ReadRate(ref bits, out int sampleRate, out int rateIndex, out error))
            return null;
        int configuration = (int)bits.Read(4);
        bool sbr = false;
        int signalled = objectType;
        if (objectType == 5 || objectType == 29)
        {
            // the rate band replication would play at, a bad one costs nothing, the core plays at its own
            sbr = true;
            ReadRate(ref bits, out _, out _, out _);
            objectType = ReadObjectType(ref bits);
            if (objectType == 22)
                bits.Skip(4);
        }
        if (bits.Overrun)
        {
            error = "this AAC audio's setup is cut short.";
            return null;
        }
        if (objectType != 2)
        {
            error = Refusal(objectType);
            return null;
        }

        bool frame960 = bits.ReadBit();
        if (bits.ReadBit())
            bits.Skip(14);
        bool extension = bits.ReadBit();
        AacProgram? program = null;
        if (configuration == 0)
        {
            program = AacProgram.Read(ref bits);
            if (program == null)
            {
                error = "this AAC audio's setup is cut short.";
                return null;
            }
        }
        if (extension)
            bits.Skip(1);
        if (bits.Overrun)
        {
            error = "this AAC audio's setup is cut short.";
            return null;
        }

        // backward compatible signalling of band replication, a sync word after the cores config. parametric stereo
        // may follow it, the core plays either way. what a fucking format
        if (!sbr && bits.Left >= 16 && bits.Read(11) == 0x2B7)
        {
            if (ReadObjectType(ref bits) == 5 && bits.ReadBit() && ReadRate(ref bits, out _, out _, out _))
                sbr = true;
        }

        var layout = program != null ? AacLayout.ForProgram(program, out error) : Numbered(configuration, out error);
        if (layout == null)
            return null;
        error = null;
        return new AacConfig(signalled, sampleRate, rateIndex, layout, frame960 ? 960 : 1024, sbr);
    }

    // profile is the ADTS field, object type minus one
    public static AacConfig? FromAdts(int profile, int rateIndex, int channelConfig, out string? error)
        => FromAdts(profile, rateIndex, channelConfig, ReadOnlySpan<byte>.Empty, out error);

    // a channel configuration of 0 leaves the layout to a program config element at the start of the first raw data
    // block, the first frame past its header and checksum, which firstBlock carries. otherwise its not read
    public static AacConfig? FromAdts(int profile, int rateIndex, int channelConfig, ReadOnlySpan<byte> firstBlock, out string? error)
    {
        int objectType = profile + 1;
        if (objectType != 2)
        {
            error = Refusal(objectType);
            return null;
        }
        if (rateIndex < 0 || rateIndex >= Rates.Length)
        {
            error = "this AAC audio uses a sample rate that does not exist.";
            return null;
        }
        AacLayout? layout;
        if (channelConfig == 0)
        {
            var program = FirstProgram(firstBlock);
            if (program == null)
            {
                error = "this AAC audio does not say how many channels it has.";
                return null;
            }
            layout = AacLayout.ForProgram(program, out error);
        }
        else
        {
            layout = Numbered(channelConfig, out error);
        }
        if (layout == null)
            return null;
        error = null;
        return new AacConfig(2, Rates[rateIndex], rateIndex, layout, 1024, false);
    }

    private static AacProgram? FirstProgram(ReadOnlySpan<byte> block)
    {
        var bits = new ClipBits(block);
        while (!bits.Overrun && bits.Left >= 3)
        {
            int id = (int)bits.Read(3);
            if (id == 5)
                return AacProgram.Read(ref bits);
            if (id == 6)
            {
                int count = (int)bits.Read(4);
                if (count == 15)
                    count += (int)bits.Read(8) - 1;
                bits.Skip(8 * count);
                continue;
            }
            if (id == 4)
            {
                bits.Skip(4);
                bool align = bits.ReadBit();
                int count = (int)bits.Read(8);
                if (count == 255)
                    count += (int)bits.Read(8);
                if (align)
                    bits.Align();
                bits.Skip(8 * count);
                continue;
            }
            return null;
        }
        return null;
    }

    private static AacLayout? Numbered(int configuration, out string? error)
    {
        var layout = AacLayout.ForConfiguration(configuration);
        if (layout != null)
        {
            error = null;
            return layout;
        }
        error = configuration == 13
            ? "this AAC audio is laid out for 22.2 speakers, which can't be played."
            : "this AAC audio names a channel layout that does not exist.";
        return null;
    }

    private static int ReadObjectType(ref ClipBits bits)
    {
        int type = (int)bits.Read(5);
        if (type == 31)
            type = 32 + (int)bits.Read(6);
        return type;
    }

    private static bool ReadRate(ref ClipBits bits, out int rate, out int rateIndex, out string? error)
    {
        int index = (int)bits.Read(4);
        if (index == 15)
        {
            rate = (int)bits.Read(24);
            rateIndex = AacBands.TableIndexFor(rate);
        }
        else if (index < Rates.Length)
        {
            rate = Rates[index];
            rateIndex = index;
        }
        else
        {
            rate = 0;
            rateIndex = 0;
            error = "this AAC audio uses a sample rate that does not exist.";
            return false;
        }
        if (rate <= 0 || rate > 384000)
        {
            error = "this AAC audio uses a sample rate that does not exist.";
            return false;
        }
        error = null;
        return true;
    }

    private static string Refusal(int objectType) => objectType switch
    {
        1 => "this AAC audio uses the Main profile, which can't be played.",
        3 => "this AAC audio uses the scalable sample rate profile, which can't be played.",
        4 => "this AAC audio uses long term prediction, which can't be played.",
        6 or 20 => "this AAC audio is scalable AAC, which can't be played.",
        17 or 19 or 21 or 22 or 24 or 25 or 26 or 27 => "this AAC audio uses error resilient coding, which can't be played.",
        23 or 39 => "this AAC audio uses the low delay profile, which can't be played.",
        42 => "this AAC audio uses unified speech and audio coding, which can't be played.",
        _ => $"this audio is MPEG-4 audio object type {objectType}, which can't be played.",
    };
}
