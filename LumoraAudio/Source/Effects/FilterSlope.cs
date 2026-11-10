// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Audio;

// dB/octave past the corner of an LP or HP, Butterworth cascade of 1, 2 or 4 second-order sections
// band-pass, notch and all-pass stack that many identical sections, peaking and shelves are always one
public enum FilterSlope
{
    Slope12,
    Slope24,
    Slope48,
}
