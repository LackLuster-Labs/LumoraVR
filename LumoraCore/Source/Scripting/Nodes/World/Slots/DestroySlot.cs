// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Script;

namespace Lumora.Core.Scripting;

[Node("World/Slots/Destroy", Capability.WorldStructure, Description = "Destroys a slot and what is under it. The script's own slot goes once the current run ends, stopping the script. With undo, judged the same, it parks the slot out of the world instead, assets and all: undo brings it back where it was, redo parks it again.",
    Keywords = "delete, despawn, kill, destroy self, redo, history, revert, ctrl z, undoable")]
[FormerName("DestroyWithUndo", Signature = "slot,bool,bool", Values = "undo=true")]
public sealed class DestroySlot : ActionNode
{
    // the form before undo, first declared so saved cards with no sig still open on it -xlinka
    [FormerForm]
    public static void Run(ScriptContext ctx, Slot? slot, bool keepAssets = false)
        => Run(ctx, slot, keepAssets, false);

    public static void Run(ScriptContext ctx, Slot? slot, bool keepAssets = false, bool undo = false)
    {
        if (undo)
            ctx.Undo.Destroy(slot);
        else if (!keepAssets)
            ScriptWrites.Destroy(ctx, slot);
        else if (ScriptReads.Reached(ctx, slot))
            ScriptSlotWrites.DestroyKeepingAssets(ctx, slot!);
    }
}
