// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Input.Worn;

// for hardware that only reports four steps, never turned into a percentage
public enum BatteryStep
{
    Unknown,
    Empty,
    Low,
    Medium,
    Full,
}
