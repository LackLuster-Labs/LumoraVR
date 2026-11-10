// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Lumora.Audio;

// one sample is one frame across channels, not one channel's value -xlinka
public interface IAudioSample<S> where S : unmanaged, IAudioSample<S>
{
    int ChannelCount { get; }
    float this[int channel] { get; }
    float AbsoluteAmplitude { get; }
    S Add(S sample);
    S Multiply(float value);
    S LerpTo(S next, float lerp);
    MonoSample ToMono();
    StereoSample ToStereo();
}
