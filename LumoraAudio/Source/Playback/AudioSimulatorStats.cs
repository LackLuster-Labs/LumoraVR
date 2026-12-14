// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Audio;

// filled by the audio thread, world side reads it for diagnostics without a lock
public struct AudioSimulatorStats
{
    public long RenderedFrames;
    public int DroppedFrames;
    public int ActiveOutputs;
    public int CulledOutputs;
    public int ActiveListeners;
    public double LastRenderMilliseconds;
    public int DeviceUnderruns;
    // peak abs sample of the last frame sent to the device, 0 = silence
    public float LastDevicePeak;
    public long NonFiniteSamples;
}
