// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;

namespace Lumora.Audio;

// byte start of every 16th frame of a raw AAC file plus the first block it holds, from one walk over the frame
// headers, the format gives its length nowhere else ffs
// frames are taken on trust while each starts where the last ended
// finding one anywhere else, the first or after junk, needs a whole frame followed by another of the same stream, a
// tag or EOF
// a trusted frame holding the start of such a frame inside it was cut off by a splice and gives way to it
// every reader walking from an entry makes the same calls and finds the same frames -xlinka
internal sealed class AdtsFrameIndex
{
    public const int Stride = 16;

    private readonly long[] _offsets;
    private readonly long[] _blocks;

    private AdtsFrameIndex(long[] offsets, long[] blocks, int frames, long blockCount, AdtsHeader first)
    {
        _offsets = offsets;
        _blocks = blocks;
        FrameCount = frames;
        BlockCount = blockCount;
        First = first;
    }

    public int FrameCount { get; }
    public long BlockCount { get; }

    public long FirstOffset => _offsets[0];

    // the first frames header, its profile, rate and channels are the streams
    public AdtsHeader First { get; }

    public static AdtsFrameIndex? Build(ClipByteReader reader, long start, out string? error)
    {
        error = null;
        long position = Math.Max(0, start);
        if (!Next(reader, ref position, -1, false, out var header))
        {
            error = "this AAC file has no audio frames in it.";
            return null;
        }
        var first = header;
        var offsets = new List<long>(1024);
        var blocks = new List<long>(1024);
        int frames = 0;
        long blockCount = 0;
        do
        {
            if (frames % Stride == 0)
            {
                offsets.Add(position);
                blocks.Add(blockCount);
            }
            frames++;
            blockCount += header.Blocks;
            position += header.FrameLength;
        }
        while (frames < int.MaxValue && Next(reader, ref position, first.Fixed, true, out header));
        return new AdtsFrameIndex(offsets.ToArray(), blocks.ToArray(), frames, blockCount, first);
    }

    // the entry at or before the frame holding a block, its offset and the block it starts with
    public void Entry(long block, out long offset, out long firstBlock)
    {
        int low = 0, high = _blocks.Length - 1;
        while (low < high)
        {
            int mid = (low + high + 1) >> 1;
            if (_blocks[mid] <= block)
                low = mid;
            else
                high = mid - 1;
        }
        offset = _offsets[low];
        firstBlock = _blocks[low];
    }

    // the next frame of the stream at or after position, fixedFields -1 = of any stream. inSync when position is
    // where a frame just ended. a few zero bytes after a frame, as some bloody writers pad, keep the walk in step
    public static bool Next(ClipByteReader reader, ref long position, int fixedFields, bool inSync, out AdtsHeader header)
    {
        Span<byte> head = stackalloc byte[AdtsHeader.Length];
        long length = reader.Length;
        bool synced = inSync;
        int padding = 0;
        while (position + AdtsHeader.Length <= length)
        {
            if (reader.ReadAt(position, head) != head.Length)
                break;
            if (AdtsHeader.TryParse(head, out header) && (fixedFields < 0 || header.Fixed == fixedFields))
            {
                long end = position + header.FrameLength;
                if (end <= length && (Followed(reader, end, header.Fixed)
                                      || synced && !HoldsFrame(reader, position + AdtsHeader.Length, end, header.Fixed)))
                    return true;
            }
            else if (TagLength(reader, position, head) is > 0 and var skip)
            {
                position += skip;
                continue;
            }
            else if (synced && head[0] == 0 && padding < MaxPadding)
            {
                padding++;
                position++;
                continue;
            }
            synced = false;
            position++;
        }
        header = default;
        return false;
    }

    private const int MaxPadding = 64;

    // what comes after a frame past a few zero bytes, another of the stream, a tag, scraps too short for a header, or the end
    private static bool Followed(ClipByteReader reader, long end, int fixedFields)
    {
        Span<byte> head = stackalloc byte[AdtsHeader.Length];
        for (int padding = 0; ; padding++)
        {
            if (reader.Length - end < AdtsHeader.Length || reader.ReadAt(end, head) != head.Length)
                return true;
            if (head[0] != 0 || padding == MaxPadding)
                break;
            end++;
        }
        if (AdtsHeader.TryParse(head, out var next) && next.Fixed == fixedFields)
            return true;
        return IsTag(head);
    }

    // a whole frame of the stream starting in [from, to) and followed as a first frame must be
    private static bool HoldsFrame(ClipByteReader reader, long from, long to, int fixedFields)
    {
        Span<byte> head = stackalloc byte[AdtsHeader.Length];
        for (long p = from; p < to && p + AdtsHeader.Length <= reader.Length; p++)
        {
            if (reader.ReadAt(p, head) != head.Length)
                return false;
            if (AdtsHeader.TryParse(head, out var inner) && inner.Fixed == fixedFields && p + inner.FrameLength <= reader.Length
                && Followed(reader, p + inner.FrameLength, fixedFields))
                return true;
        }
        return false;
    }

    private static bool IsTag(ReadOnlySpan<byte> head)
        => head[..3].SequenceEqual("ID3"u8) || head[..3].SequenceEqual("TAG"u8) || head[..3].SequenceEqual("APE"u8);

    // an ID3v2 tag between frames like radio captures carry, its whole length with the footer counted
    private static long TagLength(ClipByteReader reader, long position, Span<byte> head)
    {
        if (!head[..3].SequenceEqual("ID3"u8))
            return 0;
        Span<byte> tag = stackalloc byte[10];
        if (reader.ReadAt(position, tag) != 10 || tag[3] is < 2 or > 4 || ((tag[6] | tag[7] | tag[8] | tag[9]) & 0x80) != 0)
            return 0;
        return 10 + ((tag[6] << 21) | (tag[7] << 14) | (tag[8] << 7) | tag[9]) + ((tag[5] & 0x10) != 0 ? 10 : 0);
    }
}
