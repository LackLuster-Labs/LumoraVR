// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Math;

namespace Lumora.Core.Components.Utility;

public static class WanderNoise
{
    private const double Period = 256.0;

    // smooth noise, -1..1. session clock seconds are far past float resolution and the noise repeats every 256 units,
    // so fold in double, then narrow
    public static float At(double t)
    {
        double folded = t - System.Math.Floor(t / Period) * Period;
        return Simplex.Noise1D((float)folded);
    }
}
