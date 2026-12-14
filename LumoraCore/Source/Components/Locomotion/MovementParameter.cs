// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core;
using Lumora.Core.Math;

namespace Lumora.Core.Components;

public enum MovementParameter
{
    [OldName("MaximumTractionSlope")]
    WalkableSlope,
    [OldName("MaximumSupportSlope")]
    StandableSlope,
    [OldName("TractionSpeed")]
    WalkSpeed,
    [OldName("SlidingSpeed")]
    SlideSpeed,
    [OldName("TractionForce")]
    WalkForce,
    [OldName("SlidingForce")]
    SlideForce,
    [OldName("TractionJumpSpeed")]
    WalkJumpSpeed,
    [OldName("SlidingJumpSpeed")]
    SlideJumpSpeed,
    [OldName("MaximumGlueForce")]
    GroundHoldForce
}
