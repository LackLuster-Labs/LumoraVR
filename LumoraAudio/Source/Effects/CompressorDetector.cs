// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Audio;

// peak = louder channel, instantaneous. RMS = both averaged over 10 ms, 3 dB under peak on a sine
public enum CompressorDetector
{
    Peak,
    Rms,
}
