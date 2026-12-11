// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using System;
using Helio.UI;
using Lumora.Core.Input;

namespace Lumora.Core.Components.UI;

// append only ffs, Role is a Sync member and existing values have to keep their meaning
public enum VrKeyRole
{
    Character,
    Space,
    Backspace,
    Enter,
    Tab,
    Shift,
    Escape,
    Close,
    ArrowLeft,
    ArrowRight,
    ArrowUp,
    ArrowDown,
    Copy,
    Paste,
    CapsLock,
}
