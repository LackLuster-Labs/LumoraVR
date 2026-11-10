// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Audio;

// how much of a tracks decoded sound is heard, the edit lists first edit with media start and play length
// or with no edit list the encoders iTunSMPB freeform tag with delay, padding, original length
internal static class Mp4Gapless
{
    private static readonly uint Edts = Mp4Box.Tag("edts");
    private static readonly uint Elst = Mp4Box.Tag("elst");
    private static readonly uint Udta = Mp4Box.Tag("udta");
    private static readonly uint Meta = Mp4Box.Tag("meta");
    private static readonly uint Ilst = Mp4Box.Tag("ilst");
    private static readonly uint Free = Mp4Box.Tag("----");
    private static readonly uint Name = Mp4Box.Tag("name");
    private static readonly uint Data = Mp4Box.Tag("data");
    private static readonly uint Hdlr = Mp4Box.Tag("hdlr");
    private static readonly uint Keys = Mp4Box.Tag("keys");

    // the first edit that plays media, media time in the tracks ticks, duration in the movies, 0 = to the end
    // an empty edit in front of it would delay the track against others, a clip has no others so it gets skipped
    public static bool TryReadEdit(ClipByteReader reader, Mp4Box trak, out long mediaTime, out long duration)
    {
        mediaTime = duration = 0;
        if (!trak.TryFindPath(reader, out var elst, Edts, Elst) || !elst.TryReadVersion(reader, out int version, out _))
            return false;
        var table = new Mp4TableReader(reader);
        table.Start(elst, 4);
        if (!table.TryReadUInt32(out uint entries))
            return false;
        for (uint i = 0; i < entries && i < 1024; i++)
        {
            long segment, media;
            if (version == 1)
            {
                if (!table.TryReadUInt64(out ulong d) || !table.TryReadUInt64(out ulong m))
                    return false;
                segment = d > long.MaxValue ? 0 : (long)d;
                media = (long)m;
            }
            else
            {
                if (!table.TryReadUInt32(out uint d) || !table.TryReadUInt32(out uint m))
                    return false;
                segment = d;
                media = (int)m;
            }
            if (!table.Skip(4))
                return false;
            if (media < 0)
                continue;
            mediaTime = media;
            duration = segment;
            return true;
        }
        return false;
    }

    // the iTunSMPB tag of the track, else of the movie
    public static bool TryReadTag(ClipByteReader reader, Mp4Box trak, Mp4Box moov, out long delay, out long padding, out long original)
    {
        delay = padding = original = 0;
        return TryReadTag(reader, trak, ref delay, ref padding, ref original) || TryReadTag(reader, moov, ref delay, ref padding, ref original);
    }

    private static bool TryReadTag(ClipByteReader reader, Mp4Box holder, ref long delay, ref long padding, ref long original)
    {
        if (!holder.TryFindPath(reader, out var udta, Udta) || !udta.TryFind(reader, Meta, out var meta))
            return false;
        // a meta box is a full box, except from shit writers that leave the version out
        long children = meta.Body + 4;
        if (reader.TryReadUInt32(meta.Body + 4, out uint type) && (type == Hdlr || type == Ilst || type == Keys))
            children = meta.Body;
        if (!Mp4Box.TryFind(reader, children, meta.End, Ilst, out var ilst))
            return false;
        long position = ilst.Body;
        for (int guard = 0; guard < 4096 && Mp4Box.TryRead(reader, position, ilst.End, out var item); guard++)
        {
            position = item.End;
            if (item.Type != Free || !item.TryFind(reader, Name, out var name) || !item.TryFind(reader, Data, out var data))
                continue;
            if (!IsSmpb(reader, name))
                continue;
            int length = (int)Math.Min(data.Length - 8, 512);
            if (length <= 0)
                return false;
            Span<byte> text = stackalloc byte[length];
            if (reader.ReadAt(data.Body + 8, text) != length)
                return false;
            return TryParse(text, out delay, out padding, out original);
        }
        return false;
    }

    private static bool IsSmpb(ClipByteReader reader, Mp4Box name)
    {
        Span<byte> text = stackalloc byte[8];
        return name.Length == 12 && reader.ReadAt(name.Body + 4, text) == 8 && text.SequenceEqual("iTunSMPB"u8);
    }

    // hex words, 0, delay, padding, original length, then words nothing reads
    private static bool TryParse(ReadOnlySpan<byte> text, out long delay, out long padding, out long original)
    {
        delay = padding = original = 0;
        Span<long> words = stackalloc long[4];
        int count = 0;
        int at = 0;
        while (count < 4)
        {
            while (at < text.Length && text[at] == ' ')
                at++;
            if (at >= text.Length || text[at] == 0)
                break;
            long value = 0;
            int digits = 0;
            while (at < text.Length && text[at] != ' ' && text[at] != 0)
            {
                int digit = HexDigit(text[at++]);
                if (digit < 0 || ++digits > 16)
                    return false;
                value = value << 4 | (long)digit;
            }
            words[count++] = value;
        }
        if (count < 4 || words[1] < 0 || words[2] < 0 || words[3] < 0)
            return false;
        delay = words[1];
        padding = words[2];
        original = words[3];
        return delay > 0 || padding > 0 || original > 0;
    }

    private static int HexDigit(byte c) => c switch
    {
        >= (byte)'0' and <= (byte)'9' => c - '0',
        >= (byte)'a' and <= (byte)'f' => c - 'a' + 10,
        >= (byte)'A' and <= (byte)'F' => c - 'A' + 10,
        _ => -1,
    };
}
