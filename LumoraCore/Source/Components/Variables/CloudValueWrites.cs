// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.Variables;

public enum CloudValueWrites
{
    Ignore,
    // only on the owner's own machine
    [OldName("WriteIfOwner")]
    OwnerOnly,
    [OldName("AlwaysWrite")]
    Always,
}
