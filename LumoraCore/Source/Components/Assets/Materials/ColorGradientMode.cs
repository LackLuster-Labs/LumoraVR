// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;
using Lumora.Script;

namespace Lumora.Core.Assets;

public enum ColorGradientMode
{
    // saturation across X, value down Y, for a fixed Hue
    SaturationValue,
    // full HSV rainbow along the axis picked by Vertical
    HueStrip,
    // linear lerp ColorA -> ColorB
    TwoColor,
    // ColorA alpha 0->1 over a procedural checkerboard for a transparency preview
    AlphaRamp
}
