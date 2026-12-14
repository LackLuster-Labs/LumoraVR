// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Touch;

public enum TouchFlipTrigger
{
    // on contact, immediate, the light switch feel
    OnBegin,

    // when the tip comes away. lets the user back out by sliding off without releasing
    OnEnd,
}
