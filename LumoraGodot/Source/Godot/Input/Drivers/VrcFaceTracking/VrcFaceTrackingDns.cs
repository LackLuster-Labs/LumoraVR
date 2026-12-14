// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace Lumora.Source.Godot.Input.Drivers;

internal static class VrcFaceTrackingDns
{
    internal const string Service = "_oscjson._tcp.local";

    internal static byte[] Query()
    {
        using var stream = new MemoryStream();
        Header(stream, 0, 1, 0, 0);
        Name(stream, Service);
        U16(stream, 12);
        U16(stream, 1);
        return stream.ToArray();
    }

    internal static byte[] Answer(string instance, string host, int port, uint ttl)
    {
        using var stream = new MemoryStream();
        Header(stream, 0x8400, 0, 1, 3);
        Record(stream, Service, 12, ttl, data => Name(data, instance));
        Record(stream, instance, 33, ttl, data =>
        {
            U16(data, 0);
            U16(data, 0);
            U16(data, port);
            Name(data, host);
        });
        Record(stream, instance, 16, ttl, data => data.WriteByte(0));
        Record(stream, host, 1, ttl, data => data.Write(new byte[] { 127, 0, 0, 1 }));
        return stream.ToArray();
    }

    internal static bool Read(ReadOnlySpan<byte> data, string ownInstance, out bool question,
        out string? peer, out int port, out bool goodbye)
    {
        question = false;
        peer = null;
        port = 0;
        goodbye = false;
        if (data.Length < 12)
            return false;
        int questions = BinaryPrimitives.ReadUInt16BigEndian(data[4..]);
        int records = BinaryPrimitives.ReadUInt16BigEndian(data[6..])
            + BinaryPrimitives.ReadUInt16BigEndian(data[8..]) + BinaryPrimitives.ReadUInt16BigEndian(data[10..]);
        if (questions > 64 || records > 128)
            return false;
        bool response = (data[2] & 0x80) != 0;
        int at = 12;
        for (int i = 0; i < questions; i++)
        {
            if (!ReadName(data, ref at, out string name) || at + 4 > data.Length)
                return false;
            int type = BinaryPrimitives.ReadUInt16BigEndian(data[at..]);
            if (!response && (type == 12 || type == 33 || type == 255)
                && (name.Equals(Service, StringComparison.OrdinalIgnoreCase) || name.Equals(ownInstance, StringComparison.OrdinalIgnoreCase)))
                question = true;
            at += 4;
        }
        for (int i = 0; i < records; i++)
        {
            if (!ReadName(data, ref at, out string name) || at + 10 > data.Length)
                return false;
            int type = BinaryPrimitives.ReadUInt16BigEndian(data[at..]);
            uint ttl = BinaryPrimitives.ReadUInt32BigEndian(data[(at + 4)..]);
            int length = BinaryPrimitives.ReadUInt16BigEndian(data[(at + 8)..]);
            at += 10;
            if (length > data.Length - at)
                return false;
            if (response && type == 33 && IsPeer(name) && length >= 7)
            {
                peer = name;
                port = BinaryPrimitives.ReadUInt16BigEndian(data[(at + 4)..]);
                goodbye = ttl == 0;
            }
            else if (response && type == 12 && name.Equals(Service, StringComparison.OrdinalIgnoreCase) && ttl == 0)
            {
                int cursor = at;
                if (!ReadName(data, ref cursor, out string removed) || cursor > at + length)
                    return false;
                if (IsPeer(removed))
                {
                    peer = removed;
                    goodbye = true;
                }
            }
            at += length;
        }
        return true;
    }

    private static bool IsPeer(string name) => name.StartsWith("VRCFT-", StringComparison.OrdinalIgnoreCase)
        && name.EndsWith("." + Service, StringComparison.OrdinalIgnoreCase);

    private static bool ReadName(ReadOnlySpan<byte> data, ref int at, out string name)
    {
        name = string.Empty;
        var result = new StringBuilder();
        int cursor = at;
        bool jumped = false;
        for (int steps = 0; steps < 128; steps++)
        {
            if ((uint)cursor >= (uint)data.Length)
                return false;
            int length = data[cursor++];
            if (length == 0)
            {
                if (!jumped)
                    at = cursor;
                name = result.ToString();
                return true;
            }
            if ((length & 0xC0) == 0xC0)
            {
                if (cursor >= data.Length)
                    return false;
                int target = ((length & 0x3F) << 8) | data[cursor++];
                if (!jumped)
                    at = cursor;
                jumped = true;
                cursor = target;
                continue;
            }
            if (length > 63 || length > data.Length - cursor || result.Length + length + 1 > 255)
                return false;
            if (result.Length != 0)
                result.Append('.');
            for (int i = 0; i < length; i++)
            {
                byte c = data[cursor++];
                if (c < 32 || c > 126)
                    return false;
                result.Append((char)c);
            }
            if (!jumped)
                at = cursor;
        }
        // compression pointers can loop in a malformed datagram - xlinka
        return false;
    }

    private static void Header(Stream stream, int flags, int questions, int answers, int additional)
    {
        U16(stream, 0);
        U16(stream, flags);
        U16(stream, questions);
        U16(stream, answers);
        U16(stream, 0);
        U16(stream, additional);
    }

    private static void Record(Stream stream, string name, int type, uint ttl, Action<Stream> content)
    {
        using var body = new MemoryStream();
        content(body);
        Name(stream, name);
        U16(stream, type);
        U16(stream, type == 12 ? 1 : 0x8001);
        Span<byte> time = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(time, ttl);
        stream.Write(time);
        U16(stream, (int)body.Length);
        body.Position = 0;
        body.CopyTo(stream);
    }

    private static void Name(Stream stream, string name)
    {
        foreach (string label in name.Split('.'))
        {
            byte[] bytes = Encoding.ASCII.GetBytes(label);
            if (bytes.Length is < 1 or > 63)
                throw new ArgumentException("Invalid DNS label.", nameof(name));
            stream.WriteByte((byte)bytes.Length);
            stream.Write(bytes);
        }
        stream.WriteByte(0);
    }

    private static void U16(Stream stream, int value)
    {
        Span<byte> bytes = stackalloc byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(bytes, (ushort)value);
        stream.Write(bytes);
    }
}
