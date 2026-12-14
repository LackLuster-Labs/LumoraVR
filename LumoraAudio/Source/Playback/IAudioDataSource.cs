// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Audio;

// Read runs on the audio thread per frame per output, fill the whole buffer, stereo at the simulators rate
// never throw or wait long on a world-thread lock, on any problem just output silence
// wider than stereo means say so in ChannelCount and fill the wide read with every channel
// the mixer reads a source once per block however many outputs point at it so it never serves two readers -xlinka
public interface IAudioDataSource
{
    // 1 mono, 2 stereo, up to WideSample.MaxChannels
    int ChannelCount { get; }

    // speakers of the channels in order as AudioSpeaker bits, 0 for the usual ones for ChannelCount
    uint ChannelMask => 0;

    // false = skip this frame, like a stopped clip or muted stream. parked output doesnt count against the voice limit
    bool IsActive { get; }

    void Read(Span<StereoSample> buffer, AudioSimulator simulator);

    // every channel, the rest of each frame zero. only a source with more than two channels has to fill this itself
    void Read(Span<WideSample> buffer, AudioSimulator simulator)
    {
        StereoSample[] stereo = System.Buffers.ArrayPool<StereoSample>.Shared.Rent(buffer.Length);
        try
        {
            Span<StereoSample> span = stereo.AsSpan(0, buffer.Length);
            Read(span, simulator);
            for (int i = 0; i < buffer.Length; i++)
                buffer[i] = WideSample.FromStereo(span[i]);
        }
        finally
        {
            System.Buffers.ArrayPool<StereoSample>.Shared.Return(stereo);
        }
    }
}
