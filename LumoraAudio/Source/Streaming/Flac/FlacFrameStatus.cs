// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Audio;

internal enum FlacFrameStatus
{
    Decoded,
    // the bytes ran out before the frame did, more may make it whole
    Short,
    // not a frame, or a frame whose checks fail
    Damaged,
}
