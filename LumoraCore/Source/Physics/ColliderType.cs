// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Physics;

public enum ColliderType
{
    [OldName("NoCollision")]
    Passthrough,

    Static,

    Trigger,

    Active,

    [OldName("CharacterController")]
    CharacterOnly
}
