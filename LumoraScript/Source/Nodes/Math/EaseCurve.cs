// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

// curves for Ease and Tween Field. Smooth and Smoother are smoothsteps, already eased at both ends
// Back pulls past its start, Elastic springs past its end
public enum EaseCurve
{
    Linear,
    Smooth,
    Smoother,
    Sine,
    Quadratic,
    Cubic,
    Quartic,
    Quintic,
    Exponential,
    Circular,
    Back,
    Elastic,
    Bounce,
}
