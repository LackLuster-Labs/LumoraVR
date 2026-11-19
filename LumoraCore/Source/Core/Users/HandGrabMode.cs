// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core;

// Palm takes everything in the hands reach, Pinch only the nearest thing, Auto the nearest only while the hand is
// turned on its side, Off grabs nothing by hand but the laser still grabs
public enum HandGrabMode
{
    Palm,
    Pinch,
    Auto,
    Off,
}
