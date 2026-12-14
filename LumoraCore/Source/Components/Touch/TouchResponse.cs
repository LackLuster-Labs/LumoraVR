// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Components.Interaction;

namespace Lumora.Core.Components.Touch;

public enum TouchResponse
{
    // fired once = pressed, thrown, first contact frame
    Pressed,

    // every frame while still worked
    Pressing,

    Released,

    // latching control went on
    TurnedOn,

    // latching control went off
    TurnedOff,
}
