// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components;

// Cone = any direction up to the angle, Hinge = only about the bones own X
// Polar = about X up to the angle and about Z up to the side angle
public enum SpringChainLimit
{
    None,
    Cone,
    Hinge,
    Polar,
}
