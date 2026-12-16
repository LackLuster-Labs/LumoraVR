// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Components.UI;

// order on the first ring, held object, the tool in that hand, the users own entries, then what the pointer is on. inside
// a group its the order sources added them. ContextMenuRing has the actual places - xlinka
public enum ContextMenuGroup
{
    // held items = destroy, duplicate, save and what the held things offer
    Held,
    // create new, equip/unequip the tool
    Equip,
    // equipped tool actions
    Tool,
    // undo/redo
    History,
    // user's own movement and size
    Self,
    // everything else, world items and what the pointer is on
    Content,
}
