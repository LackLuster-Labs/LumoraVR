// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Scripting;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// a reference is stored as a real reference on the object so a save, copy or spawn still points at the same thing there -xlinka
[Node("Variables/Synced/Write Synced", Capability.Events, Description = "Keeps a value, or a slot, user, component or field, under a name on these nodes' object, for every machine to read with Read Synced. Saved with the object; a copy's references point at the copy's own parts.",
    Keywords = "replicated value, synced variable, shared value, sync, multiplayer, replicated reference, remember slot, remember user")]
[FormerName("WriteSyncedReference", Signature = "slot")]
public sealed class WriteSynced<T> : ActionNode
{
    public static bool IsValidGenericType => ScriptSynced.CanHold(typeof(T));

    public static void Run(ScriptContext ctx, string? name, T value)
    {
        if (!ScriptSynced.CheckName(name))
        {
            ctx.Fail("no name");
            return;
        }
        if (ctx.Self is not { IsDestroyed: false } home)
        {
            ctx.Fail("these nodes keep no synced values here");
            return;
        }
        if (ScriptSynced.Kept<T>.AsReference)
        {
            var element = (IWorldElement?)value;
            if (element != null && !ScriptReads.VisibleElement(ctx, element))
            {
                ctx.Fail("the value is not in this world for every machine");
                return;
            }
            var kept = ScriptObjectState.Of(home);
            if (kept.WriteReference(name!, element) && kept.References.Count == ScriptSynced.WarnValues + 1)
                ctx.Warn(ScriptWarning.SyncedValues, $"more than {ScriptSynced.WarnValues} synced references on one object");
            return;
        }
        var state = ScriptObjectState.Of(home);
        if (state.WriteSynced(name!, ScriptSynced.TypeName<T>(), ScriptSynced.Format(value)) && state.Synced.Count == ScriptSynced.WarnValues + 1)
            ctx.Warn(ScriptWarning.SyncedValues, $"more than {ScriptSynced.WarnValues} synced values on one object");
    }
}
