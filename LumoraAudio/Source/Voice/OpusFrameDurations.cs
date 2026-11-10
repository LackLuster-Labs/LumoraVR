// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Concentus;
using Concentus.Enums;

namespace Lumora.Audio;

public static class OpusFrameDurations
{
    public static float Seconds(this OpusFrameDuration duration) => duration switch
    {
        OpusFrameDuration.Ms10 => 0.01f,
        OpusFrameDuration.Ms40 => 0.04f,
        OpusFrameDuration.Ms60 => 0.06f,
        _ => 0.02f,
    };

    // samples per channel per frame at 48 kHz
    public static int FrameSize(this OpusFrameDuration duration) => duration switch
    {
        OpusFrameDuration.Ms10 => 480,
        OpusFrameDuration.Ms40 => 1920,
        OpusFrameDuration.Ms60 => 2880,
        _ => 960,
    };
}
