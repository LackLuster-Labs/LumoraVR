// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Audio;

// callable from the simulator thread except Start/Stop which are main thread
public interface IAudioDeviceOutput
{
    int SampleRate { get; }

    int FramesWritable { get; }

    // any thread may read. 0 when the device has no figure
    int FramesQueued => 0;

    // seconds from write to ear, FramesQueued plus platform latency, live
    // read this for anything that has to line up with video
    double LatencySeconds { get; }

    // times the device ran dry and played silence, since creation
    int Underruns => 0;

    // the speakers it is fed, in its own channel order. a stereo device only ever gets Write
    AudioSpeakerLayout Layout => AudioSpeakerLayout.Stereo;

    void Write(ReadOnlySpan<StereoSample> frames);

    // interleaved in Layout's order, only called while Layout is wider than stereo
    void WriteChannels(ReadOnlySpan<float> interleaved)
    {
    }

    void Start();
    void Stop();
}
