// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("World/Slots/Properties/Set Persistent", Capability.WorldWrite, Description = "Whether the world keeps the slot, and what is under it, when it saves.",
    Keywords = "save, temporary, do not save, keep")]
public sealed class SetSlotPersistent : ActionNode
{
    public static void Run(ScriptContext ctx, Slot? slot, bool persistent)
    {
        if (ScriptReads.Reached(ctx, slot))
            ScriptSlotWrites.SetPersistent(ctx, slot!, persistent);
    }
}
