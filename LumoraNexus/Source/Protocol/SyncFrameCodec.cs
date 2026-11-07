// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using Lumora.Nexus.Protocol.Compression;
using Lumora.Nexus.Protocol.Compression.lz4;
using Lumora.Nexus.Transport;

namespace Lumora.Nexus.Protocol;

// byte 0 stays the plaintext type tag, high bit flags compression. types only use 1..9, so 0x80 is always free
// compressed: [ type | 0x80 ] [ uncompressed-tail-length : LEB128 ] [ codec(frame[1..]) ]
// uncompressed frames travel verbatim (high bit clear). receiver always unwraps before dispatch -xlinka
public static class SyncFrameCodec
{
    public const byte CompressedFlag = 0x80;

    // stateless and thread safe, one instance per session. swap this to change the wire codec, framing stays the same
    private static readonly ICompressable Codec = new Lz4BlockCompressable();

    public static byte[] WrapCompressed(byte[] frame)
    {
        if (frame == null || frame.Length < 2)
            return frame!;

        int tailLen = frame.Length - 1; // everything after the type tag
        var scratch = new byte[Codec.MaxCompressedLength(tailLen)];
        int written = Codec.Compress(new ReadOnlySpan<byte>(frame, 1, tailLen), scratch);
        if (written <= 0)
            return frame; // incompressible / codec declined

        int headerLen = 1 + Varint.Length((uint)tailLen);
        if (headerLen + written >= frame.Length)
            return frame; // envelope wouldn't be smaller -> send raw

        var output = new byte[headerLen + written];
        output[0] = (byte)(frame[0] | CompressedFlag);
        int pos = Varint.Write(output, 1, (uint)tailLen);
        Buffer.BlockCopy(scratch, 0, output, pos, written);
        return output;
    }

    // same envelope into a caller-owned buffer that grows as needed, for a sender that sends each frame before
    // writing the next
    // returns the buffer, or the frame itself when compressing didn't pay. length is set to the byte count -xlinka
    public static byte[] WrapCompressed(byte[] frame, ref int length, ref byte[]? buffer)
    {
        if (frame == null || length < 2)
            return frame!;

        int tailLen = length - 1;
        int headerLen = 1 + Varint.Length((uint)tailLen);
        int needed = headerLen + Codec.MaxCompressedLength(tailLen);
        if (buffer == null || buffer.Length < needed)
            buffer = new byte[System.Math.Max(needed, 4096)];
        int written = Codec.Compress(new ReadOnlySpan<byte>(frame, 1, tailLen), new Span<byte>(buffer, headerLen, buffer.Length - headerLen));
        if (written <= 0 || headerLen + written >= length)
            return frame;

        buffer[0] = (byte)(frame[0] | CompressedFlag);
        Varint.Write(buffer, 1, (uint)tailLen);
        length = headerLen + written;
        return buffer;
    }

    // unwraps into a caller-owned buffer that grows as needed. an uncompressed frame stays in place
    // afterwards the frame is returned[offset .. offset + length) either way -xlinka
    public static byte[] UnwrapInto(byte[] data, ref int offset, ref int length, ref byte[]? buffer)
    {
        if (data == null || length <= 0)
            return data!;

        byte b0 = data[offset];
        if ((b0 & CompressedFlag) == 0)
            return data;

        int pos = offset + 1;
        uint tailLenRaw = Varint.Read(data, ref pos);
        if (tailLenRaw == 0 || tailLenRaw > (uint)NetworkLimits.MaxDecompressedFrameBytes)
            throw new InvalidDataException($"Compressed sync frame declares tail length {tailLenRaw}, cap {NetworkLimits.MaxDecompressedFrameBytes}.");
        int tailLen = (int)tailLenRaw;
        int compressedLen = (offset + length) - pos;
        if (compressedLen <= 0)
            throw new InvalidDataException("Compressed sync frame has no payload.");

        if (buffer == null || buffer.Length < 1 + tailLen)
            buffer = new byte[System.Math.Max(1 + tailLen, 4096)];
        buffer[0] = (byte)(b0 & ~CompressedFlag);
        int produced = Codec.Decompress(
            new ReadOnlySpan<byte>(data, pos, compressedLen),
            new Span<byte>(buffer, 1, tailLen),
            tailLen);
        if (produced != tailLen)
            throw new InvalidDataException($"Sync frame decompression size mismatch: got {produced}, expected {tailLen}.");
        offset = 0;
        length = 1 + tailLen;
        return buffer;
    }

    // compressed when byte 0 high bit is set. result parses from offset 0, the original array if whole, else a copy
    public static byte[] UnwrapIfCompressed(byte[] data, int offset, int length)
    {
        if (data == null || length <= 0)
            return data!;

        byte b0 = data[offset];
        if ((b0 & CompressedFlag) == 0)
        {
            if (offset == 0 && length == data.Length)
                return data;
            var slice = new byte[length];
            Buffer.BlockCopy(data, offset, slice, 0, length);
            return slice;
        }

        int pos = offset + 1;
        uint tailLenRaw = Varint.Read(data, ref pos);
        // tail length is peer declared, bound it before allocating like every other size on the receive path
        // unsigned compare so a value with bit 31 set can't slip through as a negative int -xlinka
        if (tailLenRaw == 0 || tailLenRaw > (uint)NetworkLimits.MaxDecompressedFrameBytes)
            throw new InvalidDataException($"Compressed sync frame declares tail length {tailLenRaw}, cap {NetworkLimits.MaxDecompressedFrameBytes}.");
        int tailLen = (int)tailLenRaw;
        int compressedLen = (offset + length) - pos;
        if (compressedLen <= 0)
            throw new InvalidDataException("Compressed sync frame has no payload.");

        var frame = new byte[1 + tailLen];
        frame[0] = (byte)(b0 & ~CompressedFlag); // restore the plaintext type tag
        int produced = Codec.Decompress(
            new ReadOnlySpan<byte>(data, pos, compressedLen),
            new Span<byte>(frame, 1, tailLen),
            tailLen);
        if (produced != tailLen)
            throw new InvalidDataException($"Sync frame decompression size mismatch: got {produced}, expected {tailLen}.");
        return frame;
    }

    // minimal LEB128 for the tail length. kept separate from the protocol's Write7BitEncoded so the codec stays
    // self-contained -xlinka
    private static class Varint
    {
        public static int Length(uint value)
        {
            int n = 1;
            while (value >= 0x80) { value >>= 7; n++; }
            return n;
        }

        public static int Write(byte[] buffer, int offset, uint value)
        {
            while (value >= 0x80)
            {
                buffer[offset++] = (byte)(value | 0x80);
                value >>= 7;
            }
            buffer[offset++] = (byte)value;
            return offset;
        }

        public static uint Read(byte[] buffer, ref int offset)
        {
            uint result = 0;
            int shift = 0;
            byte b;
            do
            {
                // a uint is at most 5 LEB128 bytes so refuse a malformed all-high-bit run -xlinka
                if (shift >= 35)
                    throw new InvalidDataException("Malformed compressed sync-frame length varint.");
                b = buffer[offset++];
                result |= (uint)(b & 0x7F) << shift;
                shift += 7;
            } while ((b & 0x80) != 0);
            return result;
        }
    }
}
