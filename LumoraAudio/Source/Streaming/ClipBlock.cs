// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Audio;

// one decoded block of a streamed clip
// Version is odd while the decode thread writes, a reader only copies between two equal even reads of it
internal sealed class ClipBlock
{
    public readonly float[] Samples;
    public int Block = -1;
    public int Frames;
    public int Version;

    public ClipBlock(int length)
    {
        Samples = new float[length];
    }
}
