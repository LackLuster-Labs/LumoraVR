// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using Lumora.Core;

namespace Lumora.Core.Networking;

public static class BinaryExtensions
{
    public static void Write7BitEncoded(this BinaryWriter writer, ulong value)
    {
        while (value >= 0x80)
        {
            writer.Write((byte)(value | 0x80));
            value >>= 7;
        }
        writer.Write((byte)value);
    }

    public static ulong Read7BitEncoded(this BinaryReader reader)
    {
        ulong result = 0;
        int shift = 0;
        byte b;
        
        do
        {
            if (shift >= 64)
                throw new FormatException("Invalid 7-bit encoded integer");
                
            b = reader.ReadByte();
            result |= (ulong)(b & 0x7F) << shift;
            shift += 7;
        }
        while ((b & 0x80) != 0);
        
        return result;
    }

    public static ulong Read7BitEncodedUInt64(this BinaryReader reader)
    {
        return reader.Read7BitEncoded();
    }

    public static void WriteRefID(this BinaryWriter writer, RefID refID)
    {
        writer.Write((ulong)refID);
    }

    public static RefID ReadRefID(this BinaryReader reader)
    {
        return new RefID(reader.ReadUInt64());
    }

    // use on every untrusted ReadInt32-then-ReadBytes in network decoders, a huge declared length is an OOM DoS
    public static byte[] ReadBoundedBytesInt32(this BinaryReader reader, int maxBytes)
    {
        int length = reader.ReadInt32();
        return ReadBoundedBytesCore(reader, length, maxBytes);
    }

    public static byte[] ReadBoundedBytes7Bit(this BinaryReader reader, int maxBytes)
    {
        ulong length = reader.Read7BitEncoded();
        if (length > (ulong)int.MaxValue)
            throw new InvalidDataException($"Declared length {length} overflows Int32.");
        return ReadBoundedBytesCore(reader, (int)length, maxBytes);
    }

    // throws on bound violations and short reads
    public static byte[] ReadBoundedBytes(this BinaryReader reader, int length, int maxBytes)
    {
        return ReadBoundedBytesCore(reader, length, maxBytes);
    }

    private static byte[] ReadBoundedBytesCore(BinaryReader reader, int length, int maxBytes)
    {
        if (length < 0)
            throw new InvalidDataException($"Declared length {length} is negative.");
        if (length > maxBytes)
            throw new InvalidDataException($"Declared length {length} exceeds cap {maxBytes}.");
        if (length == 0)
            return System.Array.Empty<byte>();

        var buffer = reader.ReadBytes(length);
        if (buffer.Length != length)
            throw new EndOfStreamException($"Expected {length} bytes, got {buffer.Length}.");
        return buffer;
    }

    // 7-bit byte count then UTF-8, same as BinaryReader.ReadString, but refuses to allocate past maxBytes
    public static string ReadBoundedString(this BinaryReader reader, int maxBytes)
    {
        var bytes = reader.ReadBoundedBytes7Bit(maxBytes);
        return System.Text.Encoding.UTF8.GetString(bytes);
    }
}
