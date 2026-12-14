// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Text;

namespace Lumora.Core.Networking.Osc;

// validate lengths and OSC padding before access
// unknown argument tags terminate parsing after the valid prefix because their size is unknown - xlinka
internal static class OscReader
{
    public const int MaxDepth = 8;
    public const int MaxMessagesPerPacket = 1024;

    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);

    public static bool TryRead(ReadOnlySpan<byte> data, out OscPacket? packet)
    {
        int messages = 0;
        return TryPacket(data, 0, ref messages, out packet);
    }

    private static bool TryPacket(ReadOnlySpan<byte> data, int depth, ref int messages, out OscPacket? packet)
    {
        packet = null;
        if (data.Length == 0 || (data.Length & 3) != 0)
            return false;
        if (data[0] == (byte)'#')
            return TryBundle(data, depth, ref messages, out packet);
        if (data[0] != (byte)'/' || ++messages > MaxMessagesPerPacket)
            return false;
        return TryMessage(data, out packet);
    }

    private static bool TryBundle(ReadOnlySpan<byte> data, int depth, ref int messages, out OscPacket? packet)
    {
        packet = null;
        if (depth >= MaxDepth || data.Length < 16 || !data.Slice(0, 8).SequenceEqual("#bundle\0"u8))
            return false;
        ulong time = BinaryPrimitives.ReadUInt64BigEndian(data.Slice(8));
        var elements = new List<OscPacket>();
        int at = 16;
        while (at < data.Length)
        {
            if (data.Length - at < 4)
                return false;
            int size = BinaryPrimitives.ReadInt32BigEndian(data.Slice(at));
            at += 4;
            if (size <= 0 || size > data.Length - at)
                return false;
            if (!TryPacket(data.Slice(at, size), depth + 1, ref messages, out var element))
                return false;
            elements.Add(element!);
            at += size;
        }
        packet = new OscBundle(time, elements);
        return true;
    }

    private static bool TryMessage(ReadOnlySpan<byte> data, out OscPacket? packet)
    {
        packet = null;
        int at = 0;
        if (!TryString(data, ref at, out var address) || !OscAddress.IsValid(address))
            return false;
        // no type tags, the oldest form of an argless message
        if (at == data.Length)
        {
            packet = new OscMessage(address!);
            return true;
        }
        if (data[at] != (byte)',' || !TryAscii(data, ref at, out var tags))
            return false;
        int count = tags!.Length - 1;
        if (count > OscMessage.MaxArguments)
            return false;
        var arguments = new OscArgument[count];
        int filled = 0;
        bool known = true;
        for (int i = 0; i < count && known; i++)
        {
            if (!TryArgument(data, ref at, tags[i + 1], out arguments[filled], out known))
                return false;
            if (known)
                filled++;
        }
        if (known && at != data.Length)
            return false;
        if (filled != count)
            Array.Resize(ref arguments, filled);
        packet = new OscMessage(address!, arguments);
        return true;
    }

    private static bool TryArgument(ReadOnlySpan<byte> data, ref int at, char tag, out OscArgument argument, out bool known)
    {
        argument = default;
        known = true;
        switch (tag)
        {
            case 'i':
                if (!TryInt(data, ref at, out int i))
                    return false;
                argument = OscArgument.Int(i);
                return true;
            case 'f':
                if (!TryInt(data, ref at, out int f))
                    return false;
                argument = OscArgument.Float(BitConverter.Int32BitsToSingle(f));
                return true;
            case 'c':
                if (!TryInt(data, ref at, out int c))
                    return false;
                argument = OscArgument.Byte((byte)c);
                return true;
            case 'r':
                if (!TryInt(data, ref at, out int r))
                    return false;
                argument = OscArgument.Rgba(unchecked((uint)r));
                return true;
            case 'h':
                if (!TryLong(data, ref at, out long h))
                    return false;
                argument = OscArgument.Long(h);
                return true;
            case 'd':
                if (!TryLong(data, ref at, out long d))
                    return false;
                argument = OscArgument.Double(BitConverter.Int64BitsToDouble(d));
                return true;
            case 't':
                if (!TryLong(data, ref at, out long t))
                    return false;
                argument = OscArgument.Time(unchecked((ulong)t));
                return true;
            case 's':
                if (!TryString(data, ref at, out var s))
                    return false;
                argument = OscArgument.String(s);
                return true;
            case 'S':
                if (!TryString(data, ref at, out var symbol))
                    return false;
                argument = OscArgument.Symbol(symbol);
                return true;
            case 'b':
                if (!TryInt(data, ref at, out int size) || size < 0 || size > data.Length - at)
                    return false;
                int padded = (size + 3) & ~3;
                if (padded > data.Length - at || !IsZero(data.Slice(at + size, padded - size)))
                    return false;
                argument = OscArgument.Blob(data.Slice(at, size).ToArray());
                at += padded;
                return true;
            case 'T':
                argument = OscArgument.Bool(true);
                return true;
            case 'F':
                argument = OscArgument.Bool(false);
                return true;
            case 'N':
                argument = OscArgument.Null;
                return true;
            case 'I':
                argument = OscArgument.Impulse;
                return true;
            default:
                known = false;
                return true;
        }
    }

    private static bool TryInt(ReadOnlySpan<byte> data, ref int at, out int value)
    {
        value = 0;
        if (data.Length - at < 4)
            return false;
        value = BinaryPrimitives.ReadInt32BigEndian(data.Slice(at));
        at += 4;
        return true;
    }

    private static bool TryLong(ReadOnlySpan<byte> data, ref int at, out long value)
    {
        value = 0;
        if (data.Length - at < 8)
            return false;
        value = BinaryPrimitives.ReadInt64BigEndian(data.Slice(at));
        at += 8;
        return true;
    }

    private static bool TryAscii(ReadOnlySpan<byte> data, ref int at, out string? text)
    {
        text = null;
        if (!TryBounds(data, ref at, out int start, out int length))
            return false;
        text = Encoding.ASCII.GetString(data.Slice(start, length));
        return true;
    }

    private static bool TryString(ReadOnlySpan<byte> data, ref int at, out string? text)
    {
        text = null;
        if (!TryBounds(data, ref at, out int start, out int length))
            return false;
        text = Utf8.GetString(data.Slice(start, length));
        return true;
    }

    // one null-terminated string plus padding, at ends on the next 4 byte boundary
    private static bool TryBounds(ReadOnlySpan<byte> data, ref int at, out int start, out int length)
    {
        start = at;
        length = data.Slice(at).IndexOf((byte)0);
        if (length < 0)
            return false;
        int padded = (length + 4) & ~3;
        if (padded > data.Length - at || !IsZero(data.Slice(at + length, padded - length)))
            return false;
        at += padded;
        return true;
    }

    private static bool IsZero(ReadOnlySpan<byte> bytes)
    {
        foreach (byte value in bytes)
        {
            if (value != 0)
                return false;
        }
        return true;
    }
}
