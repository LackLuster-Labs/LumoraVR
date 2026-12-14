// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Audio;

// samples arrive on the platforms capture thread, stereo at SampleRate, a mono device duplicates its channel
// Start/Stop come from the main thread -xlinka
public interface IAudioDeviceInput
{
    string Name { get; }
    string DeviceId { get; }
    int SampleRate { get; }
    bool IsSystemDefault { get; }
    bool IsCapturing { get; }

    event AudioSamplesHandler? SamplesCaptured;

    void Start();
    void Stop();
}
