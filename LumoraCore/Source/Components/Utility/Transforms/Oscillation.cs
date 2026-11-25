// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Lumora.Core.Math;

namespace Lumora.Core.Components.Utility;

public static class Oscillation
{
    // 0 at min, 1 at max. wall-clock anchored, seconds is in the tens of billions and as a float thats a resolution
    // of
    // thousands of seconds so the sine freezes. reduce the angle in double, then narrow
    public static float Unit(double seconds, float speed, float phase)
    {
        double angle = (seconds * speed + phase) % (2.0 * System.Math.PI);
        return (float)((System.Math.Sin(angle) + 1.0) * 0.5);
    }
}
