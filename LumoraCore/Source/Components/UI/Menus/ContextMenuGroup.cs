// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.UI;

// root ring order, clockwise from nine oclock. within a group its the order sources added items -xlinka
public enum ContextMenuGroup
{
    // held items = destroy, duplicate, save and what the held things offer
    Held,
    // equip/unequip the tool
    Equip,
    // undo/redo
    History,
    // user's own movement and size
    Self,
    // equipped tool actions
    Tool,
    // everything else, world items and what the pointer is on
    Content,
}
