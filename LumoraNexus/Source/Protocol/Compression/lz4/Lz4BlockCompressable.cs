// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using K4os.Compression.LZ4;

namespace Lumora.Nexus.Protocol.Compression.lz4;

public sealed class Lz4BlockCompressable : ICompressable
{
    public int MaxCompressedLength(int sourceLength) => LZ4Codec.MaximumOutputSize(sourceLength);

    public int Compress(ReadOnlySpan<byte> source, Span<byte> target)
    {
        // non-positive means it didnt fit or wasnt worth it, normalize to 0 so framing falls back to raw
        int written = LZ4Codec.Encode(source, target, LZ4Level.L00_FAST);
        return written > 0 ? written : 0;
    }

    public int Decompress(ReadOnlySpan<byte> source, Span<byte> target, int expectedLength)
    {
        return LZ4Codec.Decode(source, target);
    }
}
