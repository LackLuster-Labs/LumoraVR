// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;

namespace Lumora.Core.Networking.Sync;

// encode stream IDs as deltas from the preceding stream or user
// low bit marks a following allocation byte change and decoded ownership still needs validation - xlinka
public static class StreamEntryCodec
{
    public const int MaxEntryBytes = 64 * 1024;

    public static void WriteId(BinaryWriter writer, ref ulong previous, ulong id)
    {
        long step = (long)(id >> 8) - (long)(previous >> 8);
        ulong zigzag = (ulong)((step << 1) ^ (step >> 63));
        bool byteChanged = (byte)id != (byte)previous;
        writer.Write7BitEncodedInt64((long)((zigzag << 1) | (byteChanged ? 1UL : 0UL)));
        if (byteChanged)
            writer.Write((byte)id);
        previous = id;
    }

    public static ulong ReadId(BinaryReader reader, ref ulong previous)
    {
        ulong code = (ulong)reader.Read7BitEncodedInt64();
        ulong zigzag = code >> 1;
        long step = (long)(zigzag >> 1) ^ -(long)(zigzag & 1);
        byte userByte = (code & 1) != 0 ? reader.ReadByte() : (byte)previous;
        ulong position = (ulong)((long)(previous >> 8) + step) & RefID.MaxPosition;
        ulong id = (position << 8) | userByte;
        previous = id;
        return id;
    }

    // same over raw bytes, for a check that never reads a payload
    public static bool Next(ReadOnlySpan<byte> data, ref int position, ref ulong previous, out ulong id, out int length)
    {
        id = 0;
        length = 0;
        if (position >= data.Length || !ReadVarint(data, ref position, out ulong code))
            return false;
        ulong zigzag = code >> 1;
        long step = (long)(zigzag >> 1) ^ -(long)(zigzag & 1);
        byte userByte = (byte)previous;
        if ((code & 1) != 0)
        {
            if (position >= data.Length)
                return false;
            userByte = data[position++];
        }
        ulong place = (ulong)((long)(previous >> 8) + step) & RefID.MaxPosition;
        id = (place << 8) | userByte;
        previous = id;
        if (!ReadVarint(data, ref position, out ulong size) || size > MaxEntryBytes)
            return false;
        length = (int)size;
        return position + length <= data.Length;
    }

    private static bool ReadVarint(ReadOnlySpan<byte> data, ref int position, out ulong value)
    {
        value = 0;
        for (int shift = 0; shift < 64 && position < data.Length; shift += 7)
        {
            byte b = data[position++];
            value |= (ulong)(b & 0x7F) << shift;
            if ((b & 0x80) == 0)
                return true;
        }
        return false;
    }

    // leaves the reader at the payload. false at the end or on a malformed length
    public static bool Next(BinaryReader reader, ref ulong previous, out ulong id, out int length)
    {
        var data = reader.BaseStream;
        id = 0;
        length = 0;
        if (data.Position >= data.Length)
            return false;
        id = ReadId(reader, ref previous);
        length = reader.Read7BitEncodedInt();
        return length >= 0 && length <= MaxEntryBytes && data.Position + length <= data.Length;
    }
}
