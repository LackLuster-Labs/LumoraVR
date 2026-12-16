// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Input.Vehicles;

public enum VehicleLearnStep
{
    Move,
    // control found, waiting for it to be let go to see where it rests
    LetGo,
    // a button was pressed, so the other direction needs a second one
    OtherWay,
    Up,
    Left,
    Down,
    Done,
    GaveUp,
}
