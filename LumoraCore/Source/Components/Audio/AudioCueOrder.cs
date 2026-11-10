// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Audio;

public enum AudioCueOrder
{
    Random,
    RandomNoRepeat,
    // wraps at the end
    InOrder,
    // index wraps into the list
    ByIndex,
}
