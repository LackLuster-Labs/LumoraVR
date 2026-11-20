// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Media;

// read once a poll from the world thread, nothing here reaches into a decoder thread -xlinka
public struct VideoStats
{
    public long VideoFrames;
    public long AudioBlocks;
    public long AudioBlocksPushed;
    public long AudioBlocksLate;
    public int AudioQueued;
    public double AudioLeadSeconds;
    // negative before the first report
    public double DecoderSeconds;
    public double WantedSeconds;
    public string? State;
}
