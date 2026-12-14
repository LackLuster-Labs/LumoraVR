// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Numerics;

namespace Lumora.Audio;

// native FLAC from its metadata, first frame and last frame, never a walk over the frames
// blocks past STREAMINFO, the seek table and the Vorbis comment are skipped by length so a multi-MB cover picture
// costs nothing
// length is STREAMINFO's total if given, else the end of the last frame searched back from EOF since an encoder that
// cant seek back leaves the total at 0, thanks for that
internal static class FlacFormat
{
    private const int BlockStreamInfo = 0;
    private const int BlockSeekTable = 3;
    private const int BlockVorbisComment = 4;
    private const int BlockForbidden = 127;
    private const int SeekPointBytes = 18;
    private const int MaxSeekTableBytes = 16 << 20;
    private const string MaskField = "WAVEFORMATEXTENSIBLE_CHANNEL_MASK=";

    // a native FLAC file, its fLaC marker at start past any ID3 tag
    public static ClipLayout? TryRead(ClipByteReader reader, long start, out string? error)
    {
        try
        {
            return Read(reader, start, out error);
        }
        catch (Exception ex)
        {
            error = $"this FLAC file could not be read ({ex.Message.TrimEnd('.')}).";
            return null;
        }
    }

    private static FlacLayout? Read(ClipByteReader reader, long start, out string? error)
    {
        error = null;
        long length = reader.Length;
        Span<byte> head = stackalloc byte[4];
        Span<byte> stream = stackalloc byte[FlacStreamInfo.Length];
        if (start < 0 || reader.ReadAt(start, head) != 4 || !head.SequenceEqual("fLaC"u8))
        {
            error = "this is not a FLAC file.";
            return null;
        }

        FlacStreamInfo info = default;
        long[]? seekSamples = null;
        long[]? seekOffsets = null;
        long seekBody = 0;
        int seekSize = 0;
        uint mask = 0;
        long position = start + 4;
        long streamInfoEnd = 0;
        bool broken = false;
        for (int block = 0; ; block++)
        {
            bool readable = reader.ReadAt(position, head) == 4;
            bool last = (head[0] & 0x80) != 0;
            int type = head[0] & 0x7F;
            int size = head[1] << 16 | head[2] << 8 | head[3];
            long body = position + 4;
            if (block == 0)
            {
                if (!readable || type != BlockStreamInfo || size < FlacStreamInfo.Length || body + size > length
                    || reader.ReadAt(body, stream) != stream.Length || !FlacStreamInfo.TryParse(stream, out info))
                {
                    error = "this FLAC file has no stream information.";
                    return null;
                }
                streamInfoEnd = body + size;
            }
            else if (!readable || body + size > length || type == BlockForbidden)
            {
                // a damaged length or type past STREAMINFO loses the rest of the chain, not the audio
                // the first frame gets searched for from STREAMINFO on, checked like any frame found by sync code -xlinka
                broken = true;
                break;
            }
            else if (type == BlockSeekTable && seekSize == 0)
            {
                seekBody = body;
                seekSize = size;
            }
            else if (type == BlockVorbisComment && mask == 0)
            {
                mask = ChannelMask(reader, body, size);
            }
            position = body + size;
            if (last)
                break;
        }

        if (info.SampleRate <= 0)
        {
            error = "this FLAC file claims a sample rate of 0 Hz, which is not a sound.";
            return null;
        }
        if (info.Bits < 4)
        {
            error = $"this FLAC file claims {info.Bits} bit samples, which FLAC does not allow.";
            return null;
        }

        // an ID3v1 tag at the very end is not audio
        long end = length;
        Span<byte> tag = stackalloc byte[3];
        if (end - position >= 128 && reader.ReadAt(end - 128, tag) == 3 && tag.SequenceEqual("TAG"u8))
            end -= 128;

        var window = new FlacByteWindow(reader, end);
        var decoder = new FlacFrameDecoder(info);
        long metadataEnd = position;
        long first = metadataEnd;
        // where the metadata says frames start, else the first frame that decodes after STREAMINFO, a chain that runs
        // on into the frames would skip the ones it covered
        bool clean = !broken && FlacFrameSearch.DecodeAt(window, decoder, first);
        if (!clean && !FlacFrameSearch.FindNext(window, decoder, streamInfoEnd, end, null, out first))
        {
            error = "this FLAC file has no audio frames.";
            return null;
        }
        if (broken)
            metadataEnd = first;
        var firstHeader = decoder.Header;
        bool variable = firstHeader.Variable;
        long firstEnd = first + decoder.FrameBytes;

        // a fixed block stream numbers its frames but a few shit old encoders numbered samples under the same flag
        // the frame after the first tells which, one more or one block more -xlinka
        bool numbersAreSamples = variable;
        int nominal = firstHeader.BlockSize;
        if (!variable)
        {
            if (FlacFrameSearch.DecodeAt(window, decoder, firstEnd) && !decoder.Header.Variable)
            {
                long second = decoder.Header.Number;
                numbersAreSamples = second != firstHeader.Number + 1 && second == firstHeader.Number + firstHeader.BlockSize;
            }
            else if (info.MinBlock == info.MaxBlock && info.MaxBlock >= 16)
            {
                nominal = info.MaxBlock;
            }
        }
        long rawFirst = numbersAreSamples ? firstHeader.Number : firstHeader.Number * nominal;
        // a file cut from a longer stream starts wherever its first frame says, a damaged start keeps the streams 0
        long origin = clean ? rawFirst : 0;

        long lastEnd = -1;
        if (FlacFrameSearch.FindLast(window, decoder, first, variable, out _))
            lastEnd = (numbersAreSamples ? decoder.Header.Number : decoder.Header.Number * nominal) - origin + decoder.Header.BlockSize;

        // STREAMINFO's total is the length unless the file stops short of it, a cut off download plays what it has
        long declared = info.TotalSamples;
        long frames = declared > 0 ? (lastEnd > 0 && lastEnd < declared ? lastEnd : declared) : lastEnd;
        if (frames <= 0)
        {
            error = "this FLAC file has no audio frames.";
            return null;
        }

        if (seekSize > 0)
            ReadSeekTable(reader, seekBody, seekSize, metadataEnd, origin, frames, end, out seekSamples, out seekOffsets);

        // a mask that does not name every channel is no help placing them
        int played = Math.Min(info.Channels, WideSample.MaxChannels);
        if (BitOperations.PopCount(mask) < played)
            mask = 0;

        return new FlacLayout(info, frames, mask, first, rawFirst - origin, end, variable, numbersAreSamples, nominal, origin,
            seekSamples ?? Array.Empty<long>(), seekOffsets ?? Array.Empty<long>());
    }

    // points in sample order, placeholders and anything out of order dropped, offsets made absolute
    private static void ReadSeekTable(ClipByteReader reader, long body, int size, long firstFrame, long origin, long frames, long end,
        out long[]? samples, out long[]? offsets)
    {
        samples = null;
        offsets = null;
        if (size > MaxSeekTableBytes)
            return;
        int count = size / SeekPointBytes;
        var bytes = new byte[count * SeekPointBytes];
        if (reader.ReadAt(body, bytes) != bytes.Length)
            return;
        var keptSamples = new List<long>(count);
        var keptOffsets = new List<long>(count);
        long lastSample = -1, lastOffset = -1;
        for (int i = 0; i < count; i++)
        {
            var point = bytes.AsSpan(i * SeekPointBytes, SeekPointBytes);
            ulong sample = BinaryPrimitives.ReadUInt64BigEndian(point);
            ulong offset = BinaryPrimitives.ReadUInt64BigEndian(point[8..]);
            if (sample == ulong.MaxValue || sample > long.MaxValue || offset > long.MaxValue)
                continue;
            long at = (long)sample - origin;
            long where = firstFrame + (long)offset;
            if (at <= lastSample || where <= lastOffset || at < 0 || at >= frames || where >= end)
                continue;
            keptSamples.Add(at);
            keptOffsets.Add(where);
            lastSample = at;
            lastOffset = where;
        }
        if (keptSamples.Count == 0)
            return;
        samples = keptSamples.ToArray();
        offsets = keptOffsets.ToArray();
    }

    // WAVEFORMATEXTENSIBLE_CHANNEL_MASK comment per RFC 9639 8.6.2, 0 if none
    // vorbis comment lengths are little endian unlike the rest of FLAC for fucks sake
    private static uint ChannelMask(ClipByteReader reader, long body, int size)
    {
        long end = body + size;
        Span<byte> four = stackalloc byte[4];
        if (reader.ReadAt(body, four) != 4)
            return 0;
        long at = body + 4 + ReadLittle32(four);
        if (at + 4 > end || reader.ReadAt(at, four) != 4)
            return 0;
        long count = ReadLittle32(four);
        at += 4;
        Span<byte> text = stackalloc byte[96];
        for (long i = 0; i < count && at + 4 <= end; i++)
        {
            if (reader.ReadAt(at, four) != 4)
                return 0;
            long commentLength = ReadLittle32(four);
            at += 4;
            if (at + commentLength > end)
                return 0;
            if (commentLength > MaskField.Length && commentLength <= text.Length)
            {
                var comment = text[..(int)commentLength];
                if (reader.ReadAt(at, comment) == comment.Length && NamesMask(comment) && TryParseHex(comment[MaskField.Length..], out uint mask))
                    return mask;
            }
            at += commentLength;
        }
        return 0;
    }

    // field names are ASCII and compared without case
    private static bool NamesMask(ReadOnlySpan<byte> comment)
    {
        for (int i = 0; i < MaskField.Length; i++)
        {
            int c = comment[i];
            if (c >= 'a' && c <= 'z')
                c -= 'a' - 'A';
            if (c != MaskField[i])
                return false;
        }
        return true;
    }

    private static bool TryParseHex(ReadOnlySpan<byte> text, out uint value)
    {
        value = 0;
        text = text.Trim((byte)' ');
        if (text.Length > 2 && text[0] == '0' && (text[1] == 'x' || text[1] == 'X'))
            text = text[2..];
        if (text.Length == 0 || text.Length > 8)
            return false;
        foreach (byte c in text)
        {
            int digit = c >= '0' && c <= '9' ? c - '0' : c >= 'a' && c <= 'f' ? c - 'a' + 10 : c >= 'A' && c <= 'F' ? c - 'A' + 10 : -1;
            if (digit < 0)
                return false;
            value = value << 4 | (uint)digit;
        }
        return true;
    }

    private static long ReadLittle32(ReadOnlySpan<byte> b) => BinaryPrimitives.ReadUInt32LittleEndian(b);
}
