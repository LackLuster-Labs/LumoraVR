// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Photos;

// weakest first, the nametag shows the strongest
public enum CaptureState : byte
{
    None,
    Recording,
    Streaming,
}
