// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Script;

public enum Capability : byte
{
    Core,
    WorldRead,
    WorldWrite,
    WorldStructure,
    UsersRead,
    UsersAffect,
    Physics,
    Audio,
    Events,
    UI,
    Input,
    Web
}
