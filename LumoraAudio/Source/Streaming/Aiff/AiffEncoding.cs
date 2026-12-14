// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Audio;

internal enum AiffEncoding
{
    // two's complement, most significant byte first, left justified in whole bytes, 8 bit is signed too
    BigInteger,
    LittleInteger,
    // offset binary, silence at 128
    Unsigned8,
    Float32,
    Float64,
}
