// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.IO;

namespace Lumora.Audio;

// audio page positions on the timeline a read from the top produces, counted from every packets block size
// each packet past the first sounds a quarter of the block before it plus a quarter of its own
// granules arent trusted for this, some shit muxers stamp them a few dozen frames off. only the last one is used, to
// cut the encoder padding off the end -xlinka
internal sealed class OggPageIndex
{
    private readonly long[] _offsets;
    // where the sound stands when the page begins and the block of the packet that got it there, 0 = none yet
    private readonly long[] _startEnd;
    private readonly int[] _startBlock;
    // the blocks of the first packet this page starts and of the packet after it
    private readonly int[] _firstOwn;
    private readonly int[] _secondOwn;
    private readonly int _short;
    private readonly int _long;
    private readonly bool[] _continued;

    private OggPageIndex(long[] offsets, long[] startEnd, int[] startBlock, int[] firstOwn, int[] secondOwn, bool[] continued,
        long headerEnd, int channels, int sampleRate, long frames, int shortBlock, int longBlock)
    {
        _secondOwn = secondOwn;
        _short = shortBlock;
        _long = longBlock;
        _offsets = offsets;
        _startEnd = startEnd;
        _startBlock = startBlock;
        _firstOwn = firstOwn;
        _continued = continued;
        HeaderEnd = headerEnd;
        Channels = channels;
        SampleRate = sampleRate;
        Frames = frames;
    }

    // bytes to the first audio page, identification, comment and setup headers
    public long HeaderEnd { get; }
    public int Channels { get; }
    public int SampleRate { get; }
    public long Frames { get; }

    public static OggPageIndex? Build(ClipByteReader reader, out string? error)
    {
        error = null;
        Span<byte> head = stackalloc byte[27];
        Span<byte> lacing = stackalloc byte[255];
        Span<byte> two = stackalloc byte[2];
        var offsets = new List<long>(4096);
        var startEnd = new List<long>(4096);
        var startBlock = new List<int>(4096);
        var firstOwn = new List<int>(4096);
        var secondOwn = new List<int>(4096);
        int awaiting = -1;
        var continued = new List<bool>(4096);
        var headers = new List<byte[]>(3);
        var packet = new MemoryStream();
        long position = 0;
        int serial = 0;
        bool first = true;
        long headerEnd = -1;
        long lastGranule = 0;

        bool[]? modes = null;
        int modeBits = 0, shortBlock = 0, longBlock = 0;
        long end = 0;
        int previous = 0;
        int pending = -1;

        while (position + 27 <= reader.Length)
        {
            if (reader.ReadAt(position, head) != 27 || !head[..4].SequenceEqual("OggS"u8) || head[4] != 0)
            {
                // damaged stretch, find the next capture pattern
                position++;
                continue;
            }
            int count = head[26];
            if (reader.ReadAt(position + 27, lacing[..count]) != count)
                break;
            int body = 0;
            for (int i = 0; i < count; i++)
                body += lacing[i];
            long granule = BitConverter.ToInt64(head[6..14]);
            int pageSerial = BitConverter.ToInt32(head[14..18]);
            bool carriedOver = (head[5] & 1) != 0;
            if (first)
            {
                first = false;
                serial = pageSerial;
            }
            if (pageSerial != serial)
            {
                position += 27 + count + body;
                continue;
            }

            long at = position + 27 + count;
            if (headers.Count < 3)
            {
                // header packets, joined across pages until all three are whole
                for (int i = 0; i < count && headers.Count < 3; i++)
                {
                    var piece = new byte[lacing[i]];
                    reader.ReadAt(at, piece);
                    at += lacing[i];
                    packet.Write(piece);
                    if (lacing[i] < 255)
                    {
                        headers.Add(packet.ToArray());
                        packet.SetLength(0);
                    }
                }
                if (headers.Count == 3 && modes == null)
                {
                    if (headers[0].Length < 30 || headers[0][0] != 1 || !headers[0].AsSpan(1, 6).SequenceEqual("vorbis"u8))
                    {
                        error = "this Ogg file holds no Vorbis stream.";
                        return null;
                    }
                    shortBlock = 1 << (headers[0][28] & 15);
                    longBlock = 1 << (headers[0][28] >> 4);
                    modes = Modes(headers[2]);
                    if (modes == null)
                    {
                        error = "this Ogg file's setup header could not be read.";
                        return null;
                    }
                    for (int v = modes.Length - 1; v > 0; v >>= 1)
                        modeBits++;
                }
                position += 27 + count + body;
                continue;
            }

            if (headerEnd < 0)
                headerEnd = position;
            offsets.Add(position);
            secondOwn.Add(0);
            startEnd.Add(end);
            startBlock.Add(previous);
            continued.Add(carriedOver);
            int own = 0;
            // segments of a packet carried over from the page before belong to it until one ends it
            bool starting = !carriedOver;
            for (int i = 0; i < count; i++)
            {
                if (starting)
                {
                    starting = false;
                    pending = lacing[i] == 0 ? -2 : Block(reader, at, two, modes!, modeBits, shortBlock, longBlock);
                    if (pending > 0)
                    {
                        if (awaiting >= 0)
                        {
                            secondOwn[awaiting] = pending;
                            awaiting = -1;
                        }
                        if (own == 0)
                        {
                            own = pending;
                            awaiting = offsets.Count - 1;
                        }
                    }
                }
                at += lacing[i];
                if (lacing[i] < 255)
                {
                    // a zero-length packet sounds nothing and leaves the window as it was
                    if (pending > 0)
                    {
                        end += previous == 0 ? 0 : previous / 4 + pending / 4;
                        previous = pending;
                    }
                    pending = -1;
                    starting = true;
                }
            }
            firstOwn.Add(own);
            if (granule > 0)
                lastGranule = granule;
            position += 27 + count + body;
        }

        if (modes == null || headerEnd < 0 || offsets.Count == 0)
        {
            error = "this Ogg file has no audio stream in it.";
            return null;
        }
        int channels = headers[0][11];
        int rate = BitConverter.ToInt32(headers[0], 12);
        if (channels <= 0 || rate <= 0 || end <= 0)
        {
            error = "this Ogg file has no audio stream in it.";
            return null;
        }
        long frames = lastGranule > 0 ? Math.Min(lastGranule, end) : end;
        return new OggPageIndex(offsets.ToArray(), startEnd.ToArray(), startBlock.ToArray(), firstOwn.ToArray(), secondOwn.ToArray(),
            continued.ToArray(), headerEnd, channels, rate, frames, shortBlock, longBlock);
    }

    // block size from the packets first bits, type then mode number, 0 if not audio
    private static int Block(ClipByteReader reader, long at, Span<byte> two, bool[] modes, int modeBits, int shortBlock, int longBlock)
    {
        two.Clear();
        if (reader.ReadAt(at, two) < 1 || (two[0] & 1) != 0)
            return 0;
        int mode = ((two[0] | two[1] << 8) >> 1) & ((1 << modeBits) - 1);
        return mode < modes.Length ? (modes[mode] ? longBlock : shortBlock) : 0;
    }

    // which modes use the long block
    // modes are the last thing in the setup header before its framing bit so read it backwards, forwards means
    // walking every bloody codebook
    // each mode is 41 bits with window and transform types always zero, count in front
    // the most modes that fit wins, a shorter run can find a false count inside the real list
    private static bool[]? Modes(byte[] setup)
    {
        long last = -1;
        for (int i = setup.Length - 1; i >= 0 && last < 0; i--)
        {
            for (int b = 7; b >= 0; b--)
            {
                if ((setup[i] >> b & 1) != 0)
                {
                    last = i * 8L + b;
                    break;
                }
            }
        }
        if (last < 0)
            return null;
        for (int count = 64; count >= 1; count--)
        {
            long start = last - 6 - 41L * count;
            if (start < 0 || Field(setup, start, 6) != count - 1)
                continue;
            bool fits = true;
            for (int m = 0; m < count && fits; m++)
            {
                long at = start + 6 + 41L * m;
                fits = Field(setup, at + 1, 16) == 0 && Field(setup, at + 17, 16) == 0;
            }
            if (!fits)
                continue;
            var modes = new bool[count];
            for (int m = 0; m < count; m++)
                modes[m] = Field(setup, start + 6 + 41L * m, 1) != 0;
            return modes;
        }
        return null;
    }

    // LSB first
    private static int Field(byte[] data, long bit, int width)
    {
        int value = 0;
        for (int j = 0; j < width; j++)
        {
            long at = bit + j;
            value |= (data[at >> 3] >> (int)(at & 7) & 1) << j;
        }
        return value;
    }

    // last page whose sound starts at or before frame - margin, -1 when the target is too near the top
    public int LastBefore(long frame, long margin)
    {
        long goal = frame - margin;
        int low = 0, high = _startEnd.Length - 1, found = -1;
        while (low <= high)
        {
            int mid = (low + high) >> 1;
            if (_startEnd[mid] <= goal)
            {
                found = mid;
                low = mid + 1;
            }
            else
            {
                high = mid - 1;
            }
        }
        return found;
    }

    // where a reader started on a page first sounds, and the byte offset to start it at
    // the reader decodes the pages first packet and keeps none of it, sound starts at that packets centre
    // except a long block followed by a short one also loses the flat stretch between its centre and the short
    // overlap, vorbis is a right mess
    // only a page that begins a packet works, a page starting with the tail of one gets the tail decoded as its own
    // packet
    // false for those, for a page that begins none, and before anything has sounded, read the top from the top
    public bool TryStart(int page, out long offset, out long first)
    {
        offset = 0;
        first = 0;
        if (page <= 0 || page >= _offsets.Length || _continued[page] || _firstOwn[page] == 0 || _secondOwn[page] == 0
            || _startBlock[page] == 0)
            return false;
        offset = _offsets[page];
        first = _startEnd[page] + _startBlock[page] / 4 + _firstOwn[page] / 4;
        if (_firstOwn[page] == _long && _secondOwn[page] == _short)
            first += _long / 4 - _short / 4;
        return true;
    }
}
