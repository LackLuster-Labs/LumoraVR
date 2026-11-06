// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace Lumora.Core.Networking.Osc;

internal sealed class OscWriter
{
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);
    private static readonly byte[] BundleHead = Encoding.ASCII.GetBytes("#bundle\0");

    private readonly MemoryStream _out = new(256);

    public byte[] ToArray() => _out.ToArray();

    public void Write(OscPacket packet)
    {
        if (packet is OscBundle bundle)
            Write(bundle);
        else
            Write((OscMessage)packet);
    }

    public void Write(OscBundle bundle)
    {
        _out.Write(BundleHead);
        WriteLong(unchecked((long)bundle.TimeTag));
        foreach (var element in bundle.Elements)
        {
            long sizeAt = _out.Position;
            WriteInt(0);
            Write(element);
            long end = _out.Position;
            _out.Position = sizeAt;
            WriteInt((int)(end - sizeAt - 4));
            _out.Position = end;
        }
    }

    public void Write(OscMessage message)
    {
        WriteString(message.Address);
        var tags = new char[message.Count + 1];
        tags[0] = ',';
        for (int i = 0; i < message.Count; i++)
            tags[i + 1] = message.Arguments[i].Tag;
        WriteString(new string(tags));
        foreach (var argument in message.Arguments)
            WriteArgument(argument);
    }

    private void WriteArgument(in OscArgument argument)
    {
        switch (argument.Tag)
        {
            case 'i':
            case 'c':
                WriteInt((int)argument.AsLong);
                break;
            case 'r':
                WriteInt(unchecked((int)argument.AsRgba));
                break;
            case 'f':
                WriteInt(BitConverter.SingleToInt32Bits(argument.AsFloat));
                break;
            case 'h':
            case 't':
                WriteLong(argument.AsLong);
                break;
            case 'd':
                WriteLong(BitConverter.DoubleToInt64Bits(argument.AsDouble));
                break;
            case 's':
            case 'S':
                WriteString(argument.AsString ?? string.Empty);
                break;
            case 'b':
                var blob = argument.AsBlob ?? Array.Empty<byte>();
                WriteInt(blob.Length);
                _out.Write(blob);
                Pad(blob.Length);
                break;
        }
    }

    // an embedded zero would end the string early and misalign the rest, so the text is cut there
    private void WriteString(string text)
    {
        int zero = text.IndexOf('\0');
        var bytes = Utf8.GetBytes(zero < 0 ? text : text.Substring(0, zero));
        _out.Write(bytes);
        _out.WriteByte(0);
        Pad(bytes.Length + 1);
    }

    private void Pad(int written)
    {
        for (int i = written; (i & 3) != 0; i++)
            _out.WriteByte(0);
    }

    private void WriteInt(int value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(bytes, value);
        _out.Write(bytes);
    }

    private void WriteLong(long value)
    {
        Span<byte> bytes = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(bytes, value);
        _out.Write(bytes);
    }
}
