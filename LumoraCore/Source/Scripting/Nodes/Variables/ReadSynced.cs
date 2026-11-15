// Copyright (c) 2026 LUMORAVR LTD. All rights reserved.
// Licensed under the LumoraVR Source Available License. See LICENSE in the project root.

using Lumora.Core.Components.Scripting;
using Lumora.Script;

namespace Lumora.Core.Scripting;

// text reads any value. numbers read across number types, whole ones only into int and long
// a reference found but still null = the name is kept but its target is gone, of another kind or out of sight
[Node("Variables/Synced/Read Synced", Capability.WorldRead, Description = "A value, or a slot, user, component or field, a script on target keeps there by name, as this machine last heard it. A reference is found with nothing when what it points at is gone or of another kind.",
    Keywords = "replicated value, synced variable, shared value, sync, multiplayer, replicated reference, remembered slot, remembered user")]
[FormerName("ReadSyncedReference", Signature = "slot")]
public sealed class ReadSynced<T> : ReadNode
{
    public static bool IsValidGenericType => ScriptSynced.CanHold(typeof(T));

    [return: Port("value")]
    public static T Run(ScriptContext ctx, Slot? target, string? name, out bool found)
    {
        found = false;
        if (!ScriptReads.Visible(ctx, target) || string.IsNullOrEmpty(name))
            return default!;
        bool reference = ScriptSynced.Kept<T>.AsReference;
        var components = target!.Components;
        for (int i = 0; i < components.Count; i++)
        {
            if (components[i] is not ScriptObjectState { IsDestroyed: false } state)
                continue;
            if (reference)
            {
                if (state.FindReference(name) is not { } entry)
                    continue;
                found = true;
                return entry.Target.Target is T held && held is IWorldElement { IsDestroyed: false } element && ScriptReads.VisibleElement(ctx, element)
                    ? held
                    : default!;
            }
            if (state.TryReadSynced(name, out T value))
            {
                found = true;
                return value;
            }
        }
        return default!;
    }
}
