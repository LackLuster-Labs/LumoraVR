// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Audio;

// narrower main lobe = higher side lobes
// Hann for everyday, Blackman-Harris when it must not leak, flat-top to read a sine's level off its peak, Kaiser for
// side lobes set by beta
public enum WindowShape
{
    Rectangular,
    Hann,
    Hamming,
    Blackman,
    BlackmanHarris,
    FlatTop,
    Kaiser,
}
