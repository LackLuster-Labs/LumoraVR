// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Interaction;

// primary while carrying comes here before the hand tool's align so a reference card opens its target. carried crooked
// on the beam that press straightens it first and the next one comes here
public interface IHeldActivatable
{
    // true when handled
    bool OnHeldActivate(Grabber grabber);
}
