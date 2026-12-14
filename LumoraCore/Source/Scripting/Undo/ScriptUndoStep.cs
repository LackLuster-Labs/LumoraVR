// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

namespace Lumora.Core.Scripting;

// undo and redo go through the same writes a node makes, so the gate judges each like the original change -xlinka
internal abstract class ScriptUndoStep
{
    // captures the target's value as the batch closes. false when unchanged, the step is dropped
    public abstract bool Close();

    // false when the target is gone or the write was refused
    public abstract bool Undo(ScriptContext ctx);

    public abstract bool Redo(ScriptContext ctx);

    // step leaves every history for good, a slot it holds parked gets destroyed for real
    public virtual void Evict()
    {
    }

    // same target as another step of this kind. a batch keeps the first, which has the value from before the batch began
    public abstract bool Same(ScriptUndoStep other);

    // name for a batch with only this step
    public abstract string Describe();
}
