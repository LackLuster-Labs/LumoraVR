// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.UI;

// a row that moves with the hardware, every frame instead of with the list's ten times a second
internal interface IVehicleLiveRow
{
    void Tick();
}
