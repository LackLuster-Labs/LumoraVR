// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Interaction;

// primary while carrying comes here before the hand tool's align gesture, so a reference card can open its target, not align
public interface IHeldActivatable
{
    // true when handled
    bool OnHeldActivate(Grabber grabber);
}
