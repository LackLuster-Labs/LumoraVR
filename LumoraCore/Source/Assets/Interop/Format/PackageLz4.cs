// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.IO;
using K4os.Compression.LZ4;

namespace Lumora.Core.Assets.Interop;

// NOT the bloody LZ4 frame format, a frame decoder rejects the magic. chunked stream repeated until the end
// byte flags (bit 0 = compressed), varint originalLength, varint compressedLength (only when compressed),
// payload = a raw LZ4 block, or literal bytes when not compressed -xlinka
public static class PackageLz4
{
    private const int ChunkCompressed = 0x01;

    // guard against a corrupt length becoming a huge allocation. a chunk claiming more than this is a broken file,
    // not a big mesh
    private const int MaxChunkBytes = 256 * 1024 * 1024;

    public static byte[] Decode(ReadOnlySpan<byte> source)
    {
        using var output = new MemoryStream();
        int offset = 0;
        while (offset < source.Length)
        {
            if (!TryDecodeChunk(source, ref offset, output))
                break;
        }
        return output.ToArray();
    }

    private static bool TryDecodeChunk(ReadOnlySpan<byte> source, ref int offset, Stream output)
    {
        if (offset >= source.Length)
            return false;

        int flags = source[offset++];
        if (!TryReadVarInt(source, ref offset, out int originalLength))
            return false;
        if (originalLength <= 0 || originalLength > MaxChunkBytes)
            throw new InvalidDataException($"LZ4 chunk declares an implausible length ({originalLength}).");

        bool compressed = (flags & ChunkCompressed) != 0;
        if (!compressed)
        {
            if (offset + originalLength > source.Length)
                throw new InvalidDataException("LZ4 chunk runs past the end of the payload.");
            output.Write(source.Slice(offset, originalLength));
            offset += originalLength;
            return true;
        }

        if (!TryReadVarInt(source, ref offset, out int compressedLength))
            return false;
        if (compressedLength <= 0 || offset + compressedLength > source.Length)
            throw new InvalidDataException("LZ4 chunk runs past the end of the payload.");

        var target = new byte[originalLength];
        int written = LZ4Codec.Decode(source.Slice(offset, compressedLength), target);
        if (written != originalLength)
            throw new InvalidDataException($"LZ4 chunk decoded to {written} bytes, expected {originalLength}.");

        output.Write(target, 0, written);
        offset += compressedLength;
        return true;
    }

    // same 7-bit little-endian varint the format uses for counts and string lengths
    private static bool TryReadVarInt(ReadOnlySpan<byte> source, ref int offset, out int value)
    {
        value = 0;
        int shift = 0;
        while (offset < source.Length)
        {
            byte b = source[offset++];
            value |= (b & 0x7F) << shift;
            if ((b & 0x80) == 0)
                return true;
            shift += 7;
            if (shift > 28)
                throw new InvalidDataException("Malformed varint in LZ4 chunk header.");
        }
        return false;
    }
}
