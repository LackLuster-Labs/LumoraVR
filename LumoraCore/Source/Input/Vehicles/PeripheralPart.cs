// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Input.Vehicles;

public enum PeripheralPart : byte
{
    Button,
    // the whole axis, -1 to 1 round its middle. a stick, a wheel, a twist
    Axis,
    // the whole axis as 0 to 1, resting at its low end or at its high end. a lever or a pedal
    Rise,
    Fall,
    // one side of an axis that springs back to the middle, 0 to 1
    Plus,
    Minus,
    // Hat reads both directions at once, the rest one way each
    Hat,
    HatUp,
    HatRight,
    HatDown,
    HatLeft,
}
