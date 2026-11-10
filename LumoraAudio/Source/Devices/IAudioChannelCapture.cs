// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Audio;

// capture device wider than stereo, read per channel
// readers hold the device open on their own count, separate from Start/Stop, so a picked channel and the stereo fold
// never close each other -xlinka
public interface IAudioChannelCapture
{
    int ChannelCount { get; }

    // speakers of the channels as AudioSpeaker bits, 0 for none named
    uint ChannelMask { get; }

    event ChannelSamplesHandler? ChannelsCaptured;

    void AddChannelReader();
    void RemoveChannelReader();
}
