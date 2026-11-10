// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Audio;

// streamed clip read in order on one thread, interleaved at the clip's own channel count
public sealed class ClipReader : IDisposable
{
    private readonly ClipDecoder _decoder;

    internal ClipReader(ClipDecoder decoder, int channels)
    {
        _decoder = decoder;
        Channels = channels;
    }

    public int Channels { get; }

    public long Position => _decoder.Position;

    public void Seek(long frame) => _decoder.Seek(frame);

    // whole frames, as many as fit, 0 at the end
    public int Read(Span<float> interleaved) => _decoder.Read(interleaved);

    public void Dispose() => _decoder.Dispose();
}
