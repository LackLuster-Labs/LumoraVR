// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Audio;

// Process runs on the audio thread in place. listener chain runs on the mixed buffer after all its outputs are summed
// output chain runs on that outputs own sound, once per render, before positioning -xlinka
public interface IAudioDspFilter
{
    bool Enabled { get; }
    void Process(Span<StereoSample> buffer, int sampleRate);
    void Reset();
}
