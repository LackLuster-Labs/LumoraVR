// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Audio;

// MP4 box per ISO/IEC 14496-12, type and body range
// size 1 = a 64 bit size follows, size 0 = runs to the end of its holder
// a box claiming more than its holder has gets cut to fit so a truncated file still walks
internal readonly struct Mp4Box
{
    public readonly uint Type;
    public readonly long Start;
    public readonly long Body;
    public readonly long End;

    private Mp4Box(uint type, long start, long body, long end)
    {
        Type = type;
        Start = start;
        Body = body;
        End = end;
    }

    public long Length => End - Body;

    public static uint Tag(string fourcc)
        => (uint)(fourcc[0] << 24 | fourcc[1] << 16 | fourcc[2] << 8 | fourcc[3]);

    public static string Name(uint type)
    {
        Span<char> chars = stackalloc char[4];
        for (int i = 0; i < 4; i++)
        {
            int c = (int)(type >> (24 - 8 * i)) & 0xFF;
            chars[i] = c is >= 0x20 and < 0x7F ? (char)c : '?';
        }
        return new string(chars);
    }

    // the box at position, inside a holder that ends at limit
    public static bool TryRead(ClipByteReader reader, long position, long limit, out Mp4Box box)
    {
        box = default;
        if (position < 0 || position + 8 > limit)
            return false;
        Span<byte> head = stackalloc byte[16];
        if (reader.ReadAt(position, head[..8]) != 8)
            return false;
        long size = (uint)(head[0] << 24 | head[1] << 16 | head[2] << 8 | head[3]);
        uint type = (uint)(head[4] << 24 | head[5] << 16 | head[6] << 8 | head[7]);
        long body = position + 8;
        if (size == 1)
        {
            if (position + 16 > limit || reader.ReadAt(position + 8, head[8..16]) != 8)
                return false;
            ulong large = (ulong)head[8] << 56 | (ulong)head[9] << 48 | (ulong)head[10] << 40 | (ulong)head[11] << 32
                          | (ulong)head[12] << 24 | (ulong)head[13] << 16 | (ulong)head[14] << 8 | head[15];
            body = position + 16;
            if (large < 16 || large > long.MaxValue)
                return false;
            size = (long)large;
        }
        else if (size == 0)
        {
            size = limit - position;
        }
        else if (size < 8)
        {
            return false;
        }
        long end = size > limit - position ? limit : position + size;
        if (body > end)
            return false;
        box = new Mp4Box(type, position, body, end);
        return true;
    }

    // the first child of this type inside parent's body from offset on
    public static bool TryFind(ClipByteReader reader, long from, long limit, uint type, out Mp4Box found)
    {
        long position = from;
        for (int guard = 0; guard < MaxChildren && TryRead(reader, position, limit, out var box); guard++)
        {
            if (box.Type == type)
            {
                found = box;
                return true;
            }
            position = box.End;
        }
        found = default;
        return false;
    }

    public bool TryFind(ClipByteReader reader, uint type, out Mp4Box found)
        => TryFind(reader, Body, End, type, out found);

    // a path of children, each inside the one before
    public bool TryFindPath(ClipByteReader reader, out Mp4Box found, params uint[] path)
    {
        found = this;
        foreach (uint type in path)
        {
            if (!TryFind(reader, found.Body, found.End, type, out found))
                return false;
        }
        return true;
    }

    // a full box's version and flags
    public bool TryReadVersion(ClipByteReader reader, out int version, out int flags)
    {
        version = flags = 0;
        if (!reader.TryReadUInt32(Body, out uint head) || Length < 4)
            return false;
        version = (int)(head >> 24);
        flags = (int)(head & 0xFFFFFF);
        return true;
    }

    // more children than any real file has, so a looping or hostile one stops
    public const int MaxChildren = 1 << 20;
}
