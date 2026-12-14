// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core;
using Lumora.Core.Components.Interaction;
using Lumora.Core.Input;
using Lumora.Core.Math;

namespace Lumora.Core.Components.UI;

public enum PanelAnchor
{
    // stays where it was left
    World,
    // rides a head frame that only catches up once the user turns or walks far enough, then eases back in front
    Follow,
    // on a hand like a watch, headset only
    Wrist,
    Facing,
}
