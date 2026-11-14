// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("World/Slots/Create Child", Capability.WorldStructure, Description = "A new empty slot under parent.",
    Keywords = "spawn, add slot, new slot, create slot, make object, new object")]
public sealed class CreateChild : ActionNode
{
    [return: Port("child")]
    public static Slot? Run(ScriptContext ctx, Slot? parent, string? name = "Slot")
        => ScriptWrites.CreateChild(ctx, parent, name);
}
