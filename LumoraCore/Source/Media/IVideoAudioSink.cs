// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Core.Media;

public interface IVideoAudioSink
{
    void Configure(int channels, int sampleRate);

    // channelMask names the speakers for more than two channels, in push order
    void Configure(int channels, int sampleRate, uint channelMask) => Configure(channels, sampleRate);
    // seconds from Push to the ear. the decoder pushes audio this far ahead of its timestamp so it lands with the
    // picture, not a buffer behind
    double LatencySeconds { get; }
    void Push(ReadOnlySpan<float> interleaved);
    void Flush();
    void SetVolume(float volume);
}
