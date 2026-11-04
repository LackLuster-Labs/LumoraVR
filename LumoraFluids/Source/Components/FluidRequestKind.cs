// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Fluids;

// packed into ints so append only
public enum FluidRequestKind
{
    Remove = 0,
    UndoPour = 1,
    ClearMine = 2,
    Emit = 3,
    AdoptSubstance = 4,
    EnsureLoose = 5,
}
