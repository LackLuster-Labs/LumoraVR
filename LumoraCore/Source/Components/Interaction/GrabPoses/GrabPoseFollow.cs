// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Interaction;

// what drives a pose group, always read from the hand holding the item
public enum GrabPoseFollow
{
    // uses Blend as it is, set by hand or driven
    Nothing = 0,
    Trigger = 1,
    // 0 = just holding, 1 = squeezing hard
    Grip = 2,
}
