// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("World/Slots/Duplicate", Capability.WorldStructure, Description = "A copy of a slot and everything under it, beside the original. Nodes on it come along and run in the copy, where On Duplicated fires. Parent puts the copy under another slot; unset, it goes beside the original.",
    Keywords = "clone, copy, spawn")]
public sealed class DuplicateSlot : ActionNode
{
    [return: Port("copy")]
    public static Slot? Run(ScriptContext ctx, Slot? slot, Slot? parent = null) => ScriptWrites.Duplicate(ctx, slot, parent);
}
