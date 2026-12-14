// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using System.Collections.Generic;
using Lumora.Core.Math;

namespace Lumora.Audio;

public enum AudioRolloffCurve
{
    // 1/d past MinDistance, never silent
    Logarithmic,
    // 1/d past MinDistance, fades to silence at MaxDistance
    LogarithmicFadeOff,
    // linear from MinDistance at full to MaxDistance silent
    Linear,
}
