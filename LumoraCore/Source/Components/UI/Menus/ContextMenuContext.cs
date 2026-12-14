// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using System.Linq;
using Helio.UI;
using Lumora.Core.Audio;
using Lumora.Core.Components.Assets;
using Lumora.Core.Components.Touch;
using Lumora.Core.Math;
using LumoraLogger = Lumora.Core.Logging.Logger;

namespace Lumora.Core.Components.UI;

public sealed class ContextMenuContext
{
    public Slot? Pointer;
    public Slot? Target;

    // which hand summoned the menu, enables stick flick-select
    public Input.Chirality? Side;

    // false when no hand is known
    public bool HandHasTool(Slot? userRoot)
    {
        if (Side == null || userRoot == null)
            return false;
        foreach (var hand in OwnParts.Components<Interaction.HandTool>(userRoot))
        {
            if (hand.Side.Value == Side)
                return hand.ActiveToolItem.Target is { IsDestroyed: false };
        }
        return false;
    }

    public Interaction.Grabber? Grabber;
}
