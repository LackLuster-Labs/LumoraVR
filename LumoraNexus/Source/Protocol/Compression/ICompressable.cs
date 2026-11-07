// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Nexus.Protocol.Compression;

// implementations must be stateless and thread-safe, one instance shared across the whole session -xlinka
public interface ICompressable
{
    int MaxCompressedLength(int sourceLength);

    // returns bytes written, or 0 if it wouldn't fit in target (caller then sends raw)
    int Compress(ReadOnlySpan<byte> source, Span<byte> target);

    // target must already be sized to expectedLength
    int Decompress(ReadOnlySpan<byte> source, Span<byte> target, int expectedLength);
}
