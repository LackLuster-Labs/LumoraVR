// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System.IO;

namespace Lumora.Audio;

// read once from the headers plus the index where needed, shared by every reader of the clip, each reader gets its
// own decoder on its own stream
// Frames counts the clip as heard, priming and padding already cut -xlinka
internal abstract class ClipLayout
{
    public abstract int Channels { get; }
    public abstract int SampleRate { get; }
    public abstract long Frames { get; }

    // AudioSpeaker bits in channel order, 0 for the usual ones for the count
    public virtual uint ChannelMask => 0;

    public abstract string FormatName { get; }

    // takes the stream, the decoder disposes it
    public abstract ClipDecoder CreateDecoder(Stream stream);
}
