// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using NLayer;

namespace Lumora.Audio;

// byte and sample start of every 16th frame, from one walk over the headers
// shared by every reader of the clip, a seek lands on an entry and walks at most 15 headers -xlinka
internal sealed class MpegFrameIndex
{
    public const int Stride = 16;

    private readonly long[] _offsets;
    private readonly long[] _samples;

    private MpegFrameIndex(long[] offsets, long[] samples, int frames, long rawSamples, int channels, int sampleRate,
        int delay, int padding, int priming, MpegLayer layer)
    {
        _offsets = offsets;
        _samples = samples;
        FrameCount = frames;
        RawSamples = rawSamples;
        Channels = channels;
        SampleRate = sampleRate;
        Delay = delay;
        Padding = padding;
        Priming = priming;
        Layer = layer;
    }

    public int FrameCount { get; }
    public long RawSamples { get; }
    public int Channels { get; }
    public int SampleRate { get; }
    public MpegLayer Layer { get; }

    // encoder delay and padding from the Info/Xing encoder tag, trimmed off both ends
    public int Delay { get; }
    public int Padding { get; }

    // frames decoded and thrown away before a seek target, main data can start in earlier frames and the first
    // granule overlaps the frame before, mp3 is a pain
    public int Priming { get; }

    public long OutputFrames => Math.Max(0, RawSamples - Delay - Padding);

    public static MpegFrameIndex? Build(ClipByteReader reader, out string? error)
    {
        error = null;
        var offsets = new List<long>(1024);
        var samples = new List<long>(1024);
        long position = 0;
        long sample = 0;
        int frames = 0;
        bool tagSkipped = false;
        bool first = true;
        int delay = 0, padding = 0, channels = 0, rate = 0, mainData = 0;
        MpegLayer layer = MpegLayer.Unknown;
        while (Next(reader, ref position, frames > 0, ref tagSkipped, out var header))
        {
            int length = header.FrameLength;
            if (first)
            {
                first = false;
                if (ReadEncoderTag(reader, position, header, out delay, out padding))
                {
                    position += length;
                    continue;
                }
            }
            if (frames == 0)
            {
                channels = header.Channels;
                rate = header.SampleRate;
                layer = header.Layer;
                mainData = length - 4 - (header.HasCrc ? 2 : 0) - header.SideInfoLength;
            }
            if (frames % Stride == 0)
            {
                offsets.Add(position);
                samples.Add(sample);
            }
            frames++;
            sample += header.SampleCount;
            position += length;
        }

        if (frames == 0 || rate <= 0)
        {
            error = "this MP3 has no audio frames in it.";
            return null;
        }

        // a reservoir reaches back at most 511 bytes, at the lowest bitrates that's several frames
        int priming = layer == MpegLayer.LayerIII ? Math.Clamp((int)Math.Ceiling(511.0 / Math.Max(16, mainData)) + 2, 3, 12) : 1;
        return new MpegFrameIndex(offsets.ToArray(), samples.ToArray(), frames, sample, channels, rate, delay, padding, priming, layer);
    }

    // entry at or before a frame = byte offset, sample, frame number
    public void Entry(long frame, out long offset, out long sample, out long number)
    {
        long entry = Math.Clamp(frame / Stride, 0, _offsets.Length - 1);
        offset = _offsets[entry];
        sample = _samples[entry];
        number = entry * Stride;
    }

    // entry for a raw sample, the walk from there is the caller's
    public long EntryForSample(long rawSample)
    {
        int low = 0, high = _samples.Length - 1;
        while (low < high)
        {
            int mid = (low + high + 1) >> 1;
            if (_samples[mid] <= rawSample)
                low = mid;
            else
                high = mid - 1;
        }
        return (long)low * Stride;
    }

    // next frame header the decoder would take from position, skipping tags and junk byte by byte
    // ID3 tags skipped like the whole-file decoder does, one before the first frame, any number after
    public static bool Next(ClipByteReader reader, ref long position, bool afterFrames, ref bool tagSkipped, out MpegFrameHeader header)
    {
        header = default;
        Span<byte> tag = stackalloc byte[10];
        while (position + 4 <= reader.Length)
        {
            if (!reader.TryReadUInt32(position, out uint bits))
                return false;
            if (MpegFrameHeader.TryParse(bits, out header) && position + header.FrameLength <= reader.Length)
                return true;
            if ((!tagSkipped || afterFrames) && TagLength(reader, position, bits, tag) is > 0 and var skip)
            {
                tagSkipped = true;
                position += skip;
                continue;
            }
            position++;
        }
        return false;
    }

    private static int TagLength(ClipByteReader reader, long position, uint bits, Span<byte> tag)
    {
        if ((bits & 0xFFFFFF00u) == 0x49443300u)
        {
            if (reader.ReadAt(position, tag) != 10)
                return 0;
            int mask = tag[3] switch { 2 => 63, 3 => 31, 4 => 15, _ => -1 };
            if (mask < 0 || tag[4] == 0xFF)
                return 0;
            if (((tag[5] & mask) | (tag[6] & 0x80) | (tag[7] & 0x80) | (tag[8] & 0x80) | (tag[9] & 0x80)) != 0)
                return 0;
            return ((tag[6] << 21) | (tag[7] << 14) | (tag[8] << 7) | tag[9]) + 10;
        }
        if ((bits & 0xFFFFFF00u) == 0x54414700u)
            return (bits & 0xFF) == '+' ? 355 : 128;
        return 0;
    }

    // Info, Xing or VBRI frames carry no sound. a LAME tag after Info/Xing has the encoder's delay and padding
    private static bool ReadEncoderTag(ClipByteReader reader, long position, MpegFrameHeader header, out int delay, out int padding)
    {
        delay = 0;
        padding = 0;
        int at = header.Version == MpegVersion.Version1 && header.ChannelMode != MpegChannelMode.Mono ? 36
            : header.Version != MpegVersion.Version1 && header.ChannelMode == MpegChannelMode.Mono ? 13
            : 21;
        Span<byte> four = stackalloc byte[4];
        if (reader.ReadAt(position + at, four) != 4)
            return false;
        bool xing = four.SequenceEqual("Xing"u8) || four.SequenceEqual("Info"u8);
        if (!xing)
            return reader.ReadAt(position + 36, four) == 4 && four.SequenceEqual("VBRI"u8);

        long cursor = position + at + 4;
        if (reader.ReadAt(cursor, four) != 4)
            return true;
        int flags = four[0] << 24 | four[1] << 16 | four[2] << 8 | four[3];
        cursor += 4;
        if ((flags & 1) != 0) cursor += 4;
        if ((flags & 2) != 0) cursor += 4;
        if ((flags & 4) != 0) cursor += 100;
        if ((flags & 8) != 0) cursor += 4;
        Span<byte> lame = stackalloc byte[24];
        if (reader.ReadAt(cursor, lame) == 24 && lame[..4].SequenceEqual("LAME"u8) && (lame[9] & 0xF0) <= 16)
        {
            delay = (lame[21] << 4) | (lame[22] >> 4);
            padding = ((lame[22] & 0xF) << 8) | lame[23];
        }
        return true;
    }
}
