// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Interaction;

public enum GrabPoseSlide
{
    // follows the real hand along the axis the whole time
    Always = 0,
    // only while the controller is held lightly, a firm squeeze pins the hand where it is
    LightSqueeze = 1,
    // stays where the hand first took it
    WhenGrabbed = 2,
}
