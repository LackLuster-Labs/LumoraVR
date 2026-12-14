// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Audio;

// one reader's decoder over a streamed clip's file. frames on the clip's own timeline, interleaved at its own channel
// count
// not thread safe, one thread drives it
internal abstract class ClipDecoder : IDisposable
{
    public abstract long Position { get; }

    public abstract void Seek(long frame);

    // whole frames, as many as fit, 0 at the end
    public abstract int Read(Span<float> interleaved);

    public abstract void Dispose();
}
