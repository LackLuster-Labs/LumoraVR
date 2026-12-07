// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Components.Interaction;

public interface IGrabPoseSource
{
    // LOCAL pose to snap to, relative to the grabbed slot's parent (the grabber's holder once grabbed). false keeps
    // the grab offset -xlinka
    bool GetGrabAlignmentPose(Grabber grabber, out float3 alignedPosition, out floatQ alignedRotation, out float3 alignedScale);
}
