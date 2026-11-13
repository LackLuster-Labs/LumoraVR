// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;

namespace Lumora.Script;

// linear drag k per second over t seconds, u = k * t
// coasting covers v * t * Coast(u), a steady pull g adds g * t * t * Fall(u)
// both reduce to v * t and g * t * t / 2 at zero drag instead of 0/0, and keep precision at small drag -xlinka
internal static class DragMath
{
    // (1 - e^-u) / u, 1 at u = 0.
    public static double Coast(double u) => u == 0d ? 1d : -double.ExpM1(-u) / u;

    // (u - 1 + e^-u) / u^2, 1/2 at u = 0. the terms cancel near 0 so the series takes over there
    public static double Fall(double u)
    {
        if (Math.Abs(u) < 1e-4d)
            return 0.5d - u / 6d + u * u / 24d;
        return (u + double.ExpM1(-u)) / (u * u);
    }
}
