// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;

namespace Lumora.Audio;

// timeline position of every audio page of the first Opus stream, from page headers, lacing and the first byte or two
// of each packet. bodies are never read
// timeline counts what packets hold per RFC 6716 section 3.1, exactly what the codec outputs, granules are checked
// against it per page
// good checksums but they disagree, packets win, thats shitty muxer rounding. damaged or missing pages, granule wins,
// it gives the lost length and the decoder plays it as silence
// so a seek and a read from the top always agree and damage never shifts what follows -xlinka
internal sealed class OpusPageIndex
{
    // max loss a granule may claim, 10 min at 48 kHz, past it the granule counts as damaged
    private const long MaxLost = 48000L * 600;

    private const int MaxPage = 27 + 255 + 255 * 255;

    // untrusted files can be crafted to make the walk slow or huge, people are bastards
    // refuse past MaxPages, twelve hours at a page per 10 ms, end the walk past MaxFalseStarts false page starts in
    // damaged stretches
    private const int MaxPages = 1 << 22;
    private const int MaxFalseStarts = 4096;

    // carry-over from the previous page, none, a packet whose start was lost, one begun in the headers which counts
    // for nothing, else the carried packets samples
    private const int NoPacket = -1;
    private const int LostPacket = -2;
    private const int HeaderPacket = -3;

    private readonly long[] _offsets;
    private readonly long[] _ends;
    private readonly long[] _starts;

    private OpusPageIndex(OpusHead head, long[] offsets, long[] ends, long[] starts, long frames)
    {
        Head = head;
        _offsets = offsets;
        _ends = ends;
        _starts = starts;
        Frames = frames;
    }

    public OpusHead Head { get; }

    public int Count => _offsets.Length;

    // audible length = packet samples minus pre-skip and end trim
    public long Frames { get; }

    public long Offset(int page) => _offsets[page];

    // timeline position after the packets this page ends, pre-skip included
    public long End(int page) => _ends[page];

    // timeline position where this page's own packets begin
    public long Before(int page) => page == 0 ? 0 : _ends[page - 1];

    // start of the first packet that begins on this page, -1 if none does
    public long Start(int page) => _starts[page];

    // last page with a packet beginning at or before goal, 0 when goal is at the top
    public int PageFor(long goal)
    {
        int low = 1, high = _offsets.Length - 1, found = 0;
        while (low <= high)
        {
            int mid = (low + high) >> 1;
            if (_ends[mid - 1] <= goal)
            {
                found = mid;
                low = mid + 1;
            }
            else
            {
                high = mid - 1;
            }
        }
        while (found > 0 && (_starts[found] < 0 || _starts[found] > goal))
            found--;
        return found;
    }

    private struct Page
    {
        public long Offset;
        public long Granule;
        public uint Sequence;
        public bool Continued;
        public bool Checked;
        public bool Bad;
        public bool Completes;
        public bool EndsCarried;
        public bool Begins;
        // Own = samples of packets that begin and end on this page. Open = samples of the one begun here that runs
        // past it, -1 for none
        public int Own;
        public int Open;
    }

    public static OpusPageIndex? Build(ClipByteReader reader, out string? error)
    {
        error = null;
        long length = reader.Length;
        Span<byte> head = stackalloc byte[27];
        Span<byte> lacing = stackalloc byte[255];
        Span<byte> two = stackalloc byte[2];
        Span<byte> magic = stackalloc byte[8];
        byte[]? check = null;
        var pages = new List<Page>(1024);
        OpusHead? opus = null;
        uint serial = 0;
        // 0 = the identification header, 1 = the comment headers first page, 2 = the rest of it, 3 = audio
        int stage = 0;
        long position = 0;
        long lastStart = -1, lastEnd = -1;
        bool lastAudio = false;
        int falseStarts = MaxFalseStarts;

        while (position + 27 <= length)
        {
            int count = Header(reader, position, head, lacing);
            long size = count < 0 ? -1 : 27 + count + Sum(lacing[..count]);
            if (count < 0 || position + size > length)
            {
                // no page here, damage, junk or cut off at end of file
                // the page before may be damaged and claimed the wrong length so look for the next page inside it
                long from = position + 1;
                if (lastEnd == position && lastStart >= 0)
                {
                    bool bad;
                    if (lastAudio)
                    {
                        var last = pages[^1];
                        if (!last.Checked)
                        {
                            last.Checked = true;
                            last.Bad = !Verify(reader, last.Offset, ref check);
                            pages[^1] = last;
                        }
                        bad = last.Bad;
                    }
                    else
                    {
                        bad = !Verify(reader, lastStart, ref check);
                    }
                    if (bad)
                        from = lastStart + 1;
                }
                long next = Find(reader, from, ref check, ref falseStarts);
                if (next < 0)
                    break;
                position = next;
                lastStart = lastEnd = -1;
                lastAudio = false;
                continue;
            }

            long granule = BinaryPrimitives.ReadInt64LittleEndian(head[6..]);
            uint pageSerial = BinaryPrimitives.ReadUInt32LittleEndian(head[14..]);
            uint sequence = BinaryPrimitives.ReadUInt32LittleEndian(head[18..]);
            bool continued = (head[5] & 1) != 0;
            bool beginning = (head[5] & 2) != 0;
            bool ending = (head[5] & 4) != 0;
            long body = position + 27 + count;
            long pageStart = position;
            lastStart = position;
            lastEnd = position + size;
            lastAudio = false;
            position += size;

            if (stage == 0)
            {
                // every stream's first page comes before any other page, so past them there is no Opus stream
                if (!beginning)
                {
                    error = "this Ogg file holds no Opus stream.";
                    return null;
                }
                int run = Run(lacing[..count], 0, out _, out _);
                if (run < 8)
                    continue;
                var packet = new byte[Math.Min(run, 512)];
                reader.ReadAt(body, packet);
                if (!packet.AsSpan().StartsWith("OpusHead"u8))
                    continue;
                if (!Verify(reader, pageStart, ref check))
                {
                    error = "this Opus file's header is damaged.";
                    return null;
                }
                opus = OpusHead.TryParse(packet, out error);
                if (opus == null)
                    return null;
                serial = pageSerial;
                stage = 1;
                continue;
            }

            // other stream in a group or a later chain link, only the first Opus stream plays
            if (pageSerial != serial)
                continue;
            // same serial starting over = next chain link that reused it
            if (beginning)
                break;

            if (stage == 1)
            {
                if (!continued && count > 0 && reader.ReadAt(body, magic) == 8 && magic.SequenceEqual("OpusTags"u8))
                {
                    Run(lacing[..count], 0, out bool ends, out _);
                    // comment ends its page, packets after it on that page break the format and are dropped
                    stage = ends ? 3 : 2;
                    continue;
                }
                // no comment header, this page is the first audio page
                stage = 3;
            }
            else if (stage == 2)
            {
                if (continued)
                {
                    Run(lacing[..count], 0, out bool ends, out _);
                    if (ends)
                        stage = 3;
                    continue;
                }
                stage = 3;
            }

            var page = new Page
            {
                Offset = pageStart,
                Granule = granule,
                Sequence = sequence,
                Continued = continued,
                Open = -1,
            };
            // a run of 255s ends at a shorter segment, which ends the packet. a run reaching the page end continues
            // on the next page
            bool carried = continued;
            long at = body;
            int segment = 0;
            while (segment < count)
            {
                int bytes = Run(lacing[..count], segment, out bool ends, out int used);
                if (ends)
                {
                    page.Completes = true;
                    if (carried)
                    {
                        page.EndsCarried = true;
                    }
                    else
                    {
                        page.Begins = true;
                        page.Own += Samples(reader, at, bytes, two);
                    }
                }
                else if (!carried)
                {
                    page.Begins = true;
                    page.Open = Samples(reader, at, bytes, two);
                }
                carried = false;
                at += bytes;
                segment += used;
            }
            pages.Add(page);
            lastAudio = true;
            if (pages.Count > MaxPages)
            {
                error = "this Opus file is cut into too many pages to read.";
                return null;
            }
            if (ending)
                break;
        }

        if (opus == null)
        {
            error = "this Ogg file holds no Opus stream.";
            return null;
        }
        if (pages.Count == 0)
        {
            error = "this Opus file has no sound in it.";
            return null;
        }
        return Timeline(reader, opus, pages, ref check, out error);
    }

    // lays pages on the timeline, checks each granule against its packets' samples
    private static OpusPageIndex? Timeline(ClipByteReader reader, OpusHead opus, List<Page> pages, ref byte[]? check, out string? error)
    {
        error = null;
        int n = pages.Count;
        var offsets = new long[n];
        var ends = new long[n];
        var starts = new long[n];
        long end = 0;
        int open = HeaderPacket;
        long origin = 0;
        int anchor = -1;
        long told = 0;
        int sounding = 0;

        for (int p = 0; p < n; p++)
        {
            var page = pages[p];
            offsets[p] = page.Offset;
            bool gap = p > 0 && (page.Sequence != pages[p - 1].Sequence + 1 || pages[p - 1].Bad);
            if (gap && open >= 0)
                open = LostPacket;

            // packet carried onto this page if it ends here. one with a lost start counts as 0 until a granule says otherwise
            bool lost = false;
            int carried = 0;
            if (page.Continued && page.EndsCarried)
            {
                if (open >= 0)
                    carried = open;
                else if (open != HeaderPacket)
                    lost = true;
            }
            long pageEnd = end + carried + page.Own;

            if (page.Completes && page.Granule >= 0)
            {
                // a stream may start past granule 0, one whose first granule is short of its packets starts at 0
                if (anchor < 0)
                    origin = Math.Max(0, page.Granule - pageEnd);
                told = page.Granule - origin;
                if (told != pageEnd)
                {
                    bool damaged = gap || lost;
                    for (int q = Math.Max(anchor, 0); q <= p && !damaged; q++)
                        damaged = Damaged(reader, pages, q, ref check);
                    if (damaged && told >= end && told - end <= MaxLost)
                        pageEnd = told;
                }
                anchor = p;
            }

            if (pageEnd > end)
                sounding = p;
            ends[p] = pageEnd;
            starts[p] = page.Begins ? Math.Clamp(pageEnd - page.Own, end, pageEnd) : -1;
            end = pageEnd;

            if (page.Open >= 0)
                open = page.Open;
            else if (!page.Continued || page.EndsCarried || page.Begins)
                open = NoPacket;
            else if (gap || open == NoPacket)
                open = LostPacket;
        }

        // end trim, the last granule may keep fewer samples than the last packets hold per RFC 7845 section 4.4, only
        // from the last page with any
        long trim = 0;
        if (anchor >= sounding && told < end)
            trim = Math.Min(end - told, end - (sounding == 0 ? 0 : ends[sounding - 1]));
        long frames = end - opus.PreSkip - trim;
        if (frames <= 0)
        {
            error = "this Opus file has no sound in it.";
            return null;
        }
        return new OpusPageIndex(opus, offsets, ends, starts, frames);
    }

    private static bool Damaged(ClipByteReader reader, List<Page> pages, int at, ref byte[]? check)
    {
        var page = pages[at];
        if (!page.Checked)
        {
            page.Checked = true;
            page.Bad = !Verify(reader, page.Offset, ref check);
            pages[at] = page;
        }
        return page.Bad;
    }

    // segment count of the page header at position, reads its lacing. -1 if no page starts there
    private static int Header(ClipByteReader reader, long position, Span<byte> head, Span<byte> lacing)
    {
        if (reader.ReadAt(position, head) != 27 || !head[..4].SequenceEqual("OggS"u8) || head[4] != 0)
            return -1;
        int count = head[26];
        return reader.ReadAt(position + 27, lacing[..count]) == count ? count : -1;
    }

    private static int Sum(ReadOnlySpan<byte> lacing)
    {
        int sum = 0;
        for (int i = 0; i < lacing.Length; i++)
            sum += lacing[i];
        return sum;
    }

    // bytes of the run of segments from segment on, whether a short segment ends it on this page, segments used
    private static int Run(ReadOnlySpan<byte> lacing, int segment, out bool ends, out int used)
    {
        int bytes = 0;
        ends = false;
        int i = segment;
        while (i < lacing.Length)
        {
            int size = lacing[i++];
            bytes += size;
            if (size < 255)
            {
                ends = true;
                break;
            }
        }
        used = i - segment;
        return bytes;
    }

    private static int Samples(ClipByteReader reader, long at, int bytes, Span<byte> two)
    {
        if (bytes <= 0)
            return 0;
        two.Clear();
        reader.ReadAt(at, two[..Math.Min(2, bytes)]);
        return OpusPacket.Samples(two[0], two[1], bytes);
    }

    private static bool Verify(ClipByteReader reader, long offset, ref byte[]? check)
    {
        check ??= new byte[MaxPage];
        var page = check.AsSpan();
        if (reader.ReadAt(offset, page[..27]) != 27 || !page[..4].SequenceEqual("OggS"u8) || page[4] != 0)
            return false;
        int count = page[26];
        if (reader.ReadAt(offset + 27, page.Slice(27, count)) != count)
            return false;
        int size = 27 + count + Sum(page.Slice(27, count));
        if (reader.ReadAt(offset + 27 + count, page[(27 + count)..size]) != size - 27 - count)
            return false;
        return OggCrc.Matches(page[..size]);
    }

    // next whole page with a valid checksum from offset on, -1 if none or the false starts ran out
    private static long Find(ClipByteReader reader, long from, ref byte[]? check, ref int falseStarts)
    {
        Span<byte> chunk = stackalloc byte[4096];
        long at = from;
        while (at + 27 <= reader.Length && falseStarts > 0)
        {
            int got = reader.ReadAt(at, chunk);
            if (got < 4)
                return -1;
            int i = chunk[..got].IndexOf("OggS"u8);
            if (i < 0)
            {
                at += got - 3;
                continue;
            }
            if (Verify(reader, at + i, ref check))
                return at + i;
            falseStarts--;
            at += i + 1;
        }
        return -1;
    }
}
