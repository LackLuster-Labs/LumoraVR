// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components;

public enum ShadowCastMode
{
    Off = 0,
    On = 1,
    [OldName("ShadowOnly")]
    ShadowsOnly = 2,
    [OldName("DoubleSided")]
    TwoSided = 3
}
